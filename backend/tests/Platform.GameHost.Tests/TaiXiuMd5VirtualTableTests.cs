using System.Globalization;
using Games.TaiXiu;
using Games.TaiXiu.Md5;
using Microsoft.Extensions.Configuration;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.TaiXiu.Md5;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Md5;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu MD5's virtual table, pure (Phiếu B M2, 2026-12-17; docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §13): the same session gives the same chips on
/// every host; a guest bets one side, the window's own chips, every one down by nine tenths of the betting; what the table adds to a round is its
/// chips down so far while it takes bets and every chip once it stopped, each side's players counted once; the session's detail lists every chip
/// under its guest's name, in the order they went down, beside the real bets — its sums are the totals the round showed. Off, or with the game's
/// bots hidden, it adds nothing; a round drawn before the crowd's names were read is drawn again once they are.
/// </summary>
public sealed class TaiXiuMd5VirtualTableTests
{
    private static readonly TimeSpan Betting = TimeSpan.FromSeconds(50);
    private static readonly DateTimeOffset OpensAt = new(2026, 12, 17, 13, 0, 0, TimeSpan.Zero);
    private static readonly BusinessCalendar Vietnam = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static readonly IReadOnlyList<TaiXiuMd5Guest> Guests =
        [.. Enumerable.Range(1, 80).Select(i => new TaiXiuMd5Guest(20_000 + i, $"guest{i:00}"))];

    /// <summary>The window's chips (TXM:118, <c>listDataBet</c>).</summary>
    private static readonly long[] Chips = [1_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 10_000_000, 50_000_000];

    [Fact]
    public void A_session_draws_the_same_chips_on_every_host_and_another_session_others()
    {
        var once = TaiXiuMd5VirtualPlan.ForRound(77_001, Betting, Guests);
        var again = TaiXiuMd5VirtualPlan.ForRound(77_001, Betting, Guests);
        var next = TaiXiuMd5VirtualPlan.ForRound(77_002, Betting, Guests);

        Assert.Equal(once.Bets, again.Bets);
        Assert.NotEqual(once.Bets, next.Bets);
        Assert.InRange(once.Bets.Select(bet => bet.PlayerId).Distinct().Count(), 60, 80);
    }

    [Fact]
    public void A_guest_bets_one_side_with_the_windows_chips_and_every_chip_is_down_by_nine_tenths_of_the_betting()
    {
        var sides = new HashSet<Side>();
        for (var session = 1L; session <= 200; session++)
        {
            var round = TaiXiuMd5VirtualPlan.ForRound(session, Betting, Guests);
            Assert.All(round.Bets, bet =>
            {
                Assert.InRange(bet.At, TimeSpan.Zero, Betting * TaiXiuMd5VirtualPlan.LastShare);
                Assert.True(Chips.Any(chip => bet.Amount % chip == 0 && bet.Amount / chip is >= 1 and <= 3), $"{bet.Amount} is no click of the window's chips");
                sides.Add(bet.Side);
            });
            Assert.Equal(round.Bets.OrderBy(bet => bet.At), round.Bets);
            foreach (var guest in round.Bets.GroupBy(bet => bet.PlayerId))
            {
                Assert.Single(guest.Select(bet => bet.Side).Distinct());
                Assert.InRange(guest.Count(), 1, 3);
            }
        }

        Assert.Equal(new[] { Side.Tai, Side.Xiu }, sides.Order());
        Assert.Empty(TaiXiuMd5VirtualPlan.ForRound(1, TimeSpan.Zero, Guests).Bets);
        Assert.Empty(TaiXiuMd5VirtualPlan.ForRound(1, Betting, Guests, betChance: 0).Bets);
        Assert.Equal(Guests.Count, TaiXiuMd5VirtualPlan.ForRound(1, Betting, Guests, betChance: 100).Bets.Select(bet => bet.PlayerId).Distinct().Count());
    }

    [Fact]
    public void The_round_shows_the_chips_down_so_far_and_each_sides_players_once()
    {
        var round = TaiXiuMd5VirtualPlan.ForRound(77_001, Betting, Guests);

        Assert.Equal(default, round.ShownAt(TimeSpan.FromSeconds(-1)));
        var half = round.ShownAt(Betting / 2);
        var all = round.All;
        Assert.Equal(all, round.ShownAt(Betting * TaiXiuMd5VirtualPlan.LastShare));
        Assert.True(half.TaiStake + half.XiuStake < all.TaiStake + all.XiuStake);
        Assert.Equal(round.Bets.Where(bet => bet.Side == Side.Tai).Sum(bet => bet.Amount), all.TaiStake);
        Assert.Equal(round.Bets.Where(bet => bet.Side == Side.Xiu).Sum(bet => bet.Amount), all.XiuStake);
        Assert.Equal(round.Bets.Where(bet => bet.Side == Side.Tai).Select(bet => bet.PlayerId).Distinct().Count(), all.TaiPlayers);
        Assert.Equal(round.Bets.Where(bet => bet.Side == Side.Xiu).Select(bet => bet.PlayerId).Distinct().Count(), all.XiuPlayers);
        Assert.Equal(round.Bets.Select(bet => bet.PlayerId).Distinct().Count(), all.TaiPlayers + all.XiuPlayers);
    }

    [Fact]
    public void The_table_adds_its_chips_to_the_rounds_positions_while_it_takes_bets_and_every_chip_once_it_stopped()
    {
        var crowd = Crowd(enabled: true);
        crowd.Know(Names(40));
        var table = new TaiXiuMd5VirtualTable(crowd);
        var positions = new SideTotals(30_000, 1, 20_000, 1);
        var open = Round(RoundStatus.Open);

        var drawn = Assert.IsType<TaiXiuMd5DrawnRound>(table.DrawnOf(open.Sid, open.OpensAt, open.ClosesAt));
        Assert.NotEmpty(drawn.Plan.Bets);
        Assert.Equal(Plus(positions, drawn.Plan.ShownAt(TimeSpan.FromSeconds(20))), table.Shown(open, positions, TimeSpan.FromSeconds(20)));
        Assert.Equal(Plus(positions, drawn.Plan.All), table.Shown(open with { Status = RoundStatus.Closed }, positions, TimeSpan.FromSeconds(20)));
        Assert.Equal(Plus(positions, drawn.Plan.All), table.Shown(open with { Status = RoundStatus.Settled }, positions, TimeSpan.Zero));
        // Kept: the same plan however the names change after it was drawn.
        crowd.Know(Names(5));
        Assert.Same(drawn, table.DrawnOf(open.Sid, open.OpensAt, open.ClosesAt));
    }

    [Fact]
    public void The_sessions_detail_lists_every_chip_under_its_guests_name_in_the_order_they_went_down_and_its_sums_are_the_rounds_totals()
    {
        var crowd = Crowd(enabled: true);
        crowd.Know(Names(40));
        var table = new TaiXiuMd5VirtualTable(crowd);
        var round = Round(RoundStatus.Settled);
        var real = new Md5SessionBet(7, "player7", Side.Tai, 30_000, OpensAt.AddSeconds(10));
        var session = new Md5Session(round.Sid, round.OpensAt, new string('a', 32), new Dice(1, 2, 3), "rs", [real]) { ClosesAt = round.ClosesAt };

        var detailed = table.WithGuests(session);

        var plan = table.DrawnOf(round.Sid, round.OpensAt, round.ClosesAt)!.Plan;
        Assert.Equal(plan.Bets.Count + 1, detailed.Bets.Count);
        Assert.Contains(real, detailed.Bets);
        Assert.Equal(detailed.Bets.OrderBy(bet => bet.PlacedAt), detailed.Bets);
        Assert.All(detailed.Bets.Where(bet => bet != real), bet => Assert.Equal($"name{bet.PlayerId - 600}", bet.DisplayName));
        var shown = table.Shown(round, new SideTotals(30_000, 1, 0, 0), TimeSpan.Zero);
        Assert.Equal(shown.TaiStake, detailed.Bets.Where(bet => bet.Side == Side.Tai).Sum(bet => bet.Amount));
        Assert.Equal(shown.XiuStake, detailed.Bets.Where(bet => bet.Side == Side.Xiu).Sum(bet => bet.Amount));
        Assert.Equal(shown.TaiPlayers, detailed.Bets.Where(bet => bet.Side == Side.Tai).Select(bet => bet.PlayerId).Distinct().Count());
        Assert.Equal(shown.XiuPlayers, detailed.Bets.Where(bet => bet.Side == Side.Xiu).Select(bet => bet.PlayerId).Distinct().Count());
    }

    [Fact]
    public void Off_or_with_the_games_bots_hidden_the_table_adds_nothing()
    {
        var positions = new SideTotals(30_000, 1, 20_000, 1);
        var round = Round(RoundStatus.Open);
        var session = new Md5Session(round.Sid, round.OpensAt, new string('a', 32), new Dice(1, 2, 3), "rs", []) { ClosesAt = round.ClosesAt };

        var off = Crowd(enabled: false);
        off.Know(Names(40));
        var offTable = new TaiXiuMd5VirtualTable(off);
        Assert.Equal(positions, offTable.Shown(round, positions, Betting));
        Assert.Same(session, offTable.WithGuests(session));
        Assert.Null(offTable.DrawnOf(round.Sid, round.OpensAt, round.ClosesAt));

        var hidden = Crowd(enabled: true, new FixedKnobs(Settings(visible: false)));
        hidden.Know(Names(40));
        Assert.Empty(hidden.GuestsAt(OpensAt));
        Assert.Equal(positions, new TaiXiuMd5VirtualTable(hidden).Shown(round, positions, Betting));

        // The settings' bet share: none of the guests bets at 0 %.
        var still = Crowd(enabled: true, new FixedKnobs(Settings(visible: true, betPercent: 0)));
        still.Know(Names(40));
        Assert.NotEmpty(still.GuestsAt(OpensAt));
        Assert.Equal(positions, new TaiXiuMd5VirtualTable(still).Shown(round, positions, Betting));
    }

    [Fact]
    public void A_round_asked_of_before_the_crowds_names_are_read_is_drawn_once_they_are()
    {
        var crowd = Crowd(enabled: true);
        var table = new TaiXiuMd5VirtualTable(crowd);
        var positions = new SideTotals(30_000, 1, 0, 0);
        var round = Round(RoundStatus.Open);

        Assert.Equal(positions, table.Shown(round, positions, Betting));
        crowd.Know([]);
        Assert.False(crowd.Knows);
        Assert.Equal(positions, table.Shown(round, positions, Betting));

        crowd.Know(Names(40));
        Assert.True(crowd.Knows);
        Assert.NotEqual(positions, table.Shown(round, positions, Betting));
        Assert.NotEmpty(table.DrawnOf(round.Sid, round.OpensAt, round.ClosesAt)!.Plan.Bets);
    }

    [Fact]
    public void The_table_keeps_the_plans_of_its_newest_sessions_alone()
    {
        var crowd = Crowd(enabled: true);
        crowd.Know(Names(40));
        var table = new TaiXiuMd5VirtualTable(crowd);
        var first = table.DrawnOf(1, OpensAt, OpensAt + Betting);
        for (var sid = 2L; sid <= TaiXiuMd5VirtualTable.PlansKept; sid++)
        {
            table.DrawnOf(sid, OpensAt, OpensAt + Betting);
        }

        Assert.Same(first, table.DrawnOf(1, OpensAt, OpensAt + Betting));
        table.DrawnOf(TaiXiuMd5VirtualTable.PlansKept + 1, OpensAt, OpensAt + Betting);
        var again = table.DrawnOf(1, OpensAt, OpensAt + Betting);
        Assert.NotSame(first, again);
        Assert.Equal(first!.Plan.Bets, again!.Plan.Bets);
    }

    private static SideTotals Plus(SideTotals positions, SideTotals guests) =>
        new(positions.TaiStake + guests.TaiStake, positions.TaiPlayers + guests.TaiPlayers, positions.XiuStake + guests.XiuStake, positions.XiuPlayers + guests.XiuPlayers);

    private static RoundRecord Round(RoundStatus status) =>
        new(1, 77_001, status, new RoundParameters(Betting, TimeSpan.FromSeconds(15), 200, 1_000), OpensAt, OpensAt + Betting, null, null, null, null, null);

    private static TaiXiuMd5Crowd Crowd(bool enabled, IBotKnobs? knobs = null) =>
        new(new TaiXiuMd5BotOptions { Enabled = enabled }, Uses(), Vietnam, knobs);

    private static CrowdUses Uses() => CrowdUses.From(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = "40",
            // The guests stand for their whole stint: as many at the table at any hour.
            [$"{CrowdUses.UsesKey}:{TaiXiuMd5Game.GameId}:Guests:Size"] = "20",
            [$"{CrowdUses.UsesKey}:{TaiXiuMd5Game.GameId}:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        })
        .Build());

    private static IReadOnlyList<TaiXiuMd5CrowdName> Names(int count) =>
        [.. Enumerable.Range(1, count).Select(i => new TaiXiuMd5CrowdName(600 + i, "name" + i.ToString(CultureInfo.InvariantCulture), DateTimeOffset.UnixEpoch))];

    private static BotGameSettings Settings(bool visible, short? betPercent = null) => new(
        TaiXiuMd5Game.GameId, visible, new CrowdPlace(0, 20), new CrowdPlace(20, CrowdNames.StintMinutes), [.. Enumerable.Repeat((short)1000, 24)], 0,
        BetPercent: betPercent);
}
