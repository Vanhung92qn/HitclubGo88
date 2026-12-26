using System.Globalization;
using Games.Aviator;
using Games.Aviator.Classic;
using Microsoft.Extensions.Configuration;
using Platform.Core.Time;
using Platform.GameHost.Games.Aviator;
using Platform.GameHost.Games.Aviator.Classic;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.GameHost.Tests;

/// <summary>
/// Aviator Classic's virtual table, pure (docs/cong/go88/HOP-DONG-AVIATOR.md §5.8): the same round gives the same bets on every host; a guest
/// leaves at a rate of its own, told once the bird has flown to it; 🔴 two rounds alike but for their crash show the same guests at every look
/// before the first of them comes down; at the settle whoever the bird did not carry to its rate has lost; the jackpot takes exactly what was
/// shown staked, and nothing decides an ask while this host cannot say what that was.
/// </summary>
public sealed class AviatorClassicVirtualTableTests
{
    private static readonly DateTimeOffset OpensAt = new(2026, 12, 26, 13, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset FlyingAt = OpensAt + ClassicRules.Schedule.Betting + ClassicRules.Schedule.TakeOff;
    private static readonly BusinessCalendar Vietnam = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
    private static readonly RateCurve Curve = ClassicRules.Curve;

    [Fact]
    public void A_round_draws_the_same_bets_on_every_host_each_within_what_a_player_could_bet()
    {
        var guests = Enumerable.Range(1, 200).Select(i => new AviatorClassicGuest(20_000 + i, $"guest{i}")).ToList();
        var once = AviatorClassicVirtualPlan.ForRound(77_001, ClassicRules.Schedule.Betting, guests, 60);

        Assert.Equal(once, AviatorClassicVirtualPlan.ForRound(77_001, ClassicRules.Schedule.Betting, guests, 60));
        Assert.NotEqual(once, AviatorClassicVirtualPlan.ForRound(77_002, ClassicRules.Schedule.Betting, guests, 60));
        Assert.InRange(once.Select(bet => bet.Guest).Distinct().Count(), 90, 150);
        Assert.Equal(once.OrderBy(bet => bet.PlacedMs), once);
        Assert.Equal(once.Count, once.Select(bet => (bet.Guest, bet.Panel)).Distinct().Count());
        Assert.All(once, bet =>
        {
            Assert.InRange(bet.Stake, BetAdmission.LeastStake, BetAdmission.MostStake);
            Assert.InRange(bet.Panel, BetAdmission.PanelOne, BetAdmission.PanelTwo);
            Assert.InRange(bet.PlacedMs, 0, (long)(ClassicRules.Schedule.Betting.TotalMilliseconds * AviatorClassicVirtualPlan.BettingShare));
            Assert.InRange(bet.TargetRate, BetAdmission.LeastAutoRate, BetAdmission.MostAutoRate);
        });
        // They leave at rates of their own, not all together.
        Assert.True(once.Select(bet => bet.TargetRate).Distinct().Count() > 30);
        Assert.Empty(AviatorClassicVirtualPlan.ForRound(77_001, ClassicRules.Schedule.Betting, guests, 0));
    }

    [Fact]
    public void A_guest_is_told_out_once_the_bird_has_flown_to_its_rate_and_whoever_it_did_not_carry_there_has_lost()
    {
        var table = Table();
        const int Crash = 200;

        // On the ground: the bets put down so far, then all of them.
        var early = table.BetsOf(Open(OpensAt.AddSeconds(3)));
        var all = table.BetsOf(Open(OpensAt + ClassicRules.Schedule.Betting));
        Assert.InRange(early.Count, 1, all.Count - 1);
        Assert.Equal(early, all.Take(early.Count));
        Assert.All(all, bet => Assert.Equal((AviatorBetStatus.Open, null, null, false), (bet.Status, bet.CashRate, bet.Won, bet.Auto)));
        Assert.Equal(all.Count, all.Select(bet => bet.Id).Distinct().Count());
        Assert.All(all, bet => Assert.True(bet.Id < 0));

        // In the air: at every look, exactly those whose rate the bird has reached; never one that is still to come.
        var out1 = 0;
        for (var flown = 0L; flown < Curve.MsOf(Crash); flown += 50)
        {
            var bets = table.BetsOf(Flying(flown));
            Assert.Equal(all.Count, bets.Count);
            Assert.All(bets.Where(bet => bet.Status == AviatorBetStatus.CashedOut), bet =>
            {
                Assert.InRange(bet.CashRate!.Value, BetAdmission.LeastAutoRate, Curve.AtMs(flown));
                Assert.Equal(Payout.Won(bet.Stake, bet.CashRate.Value, ClassicRules.Version), bet.Won);
            });
            var left = bets.Count(bet => bet.Status == AviatorBetStatus.CashedOut);
            Assert.True(left >= out1, "a guest that left came back");
            out1 = left;
        }

        Assert.InRange(out1, 1, all.Count - 1);

        // Past its crash, not settled yet: the clock says further than the bird went, and nobody is told out by it.
        Assert.DoesNotContain(table.BetsOf(Flying(Curve.MsOf(Crash) + 5_000, down: true)), bet => bet.Status == AviatorBetStatus.CashedOut);

        // Settled: whoever was told out stays out, whatever the bird did not reach is lost.
        var settled = table.BetsOf(Flying(0) with { Status = AviatorRoundStatus.Settled, CrashRate = Crash, CrashMs = (int)Curve.MsOf(Crash) });
        Assert.All(settled, bet => Assert.Equal(bet.Status == AviatorBetStatus.CashedOut, bet.Won is not null));
        Assert.InRange(settled.Count(bet => bet.Status == AviatorBetStatus.CashedOut), out1, all.Count - 1);
        Assert.Equal(all.Count, settled.Count(bet => bet.Status is AviatorBetStatus.CashedOut or AviatorBetStatus.Lost));
        Assert.All(settled.Where(bet => bet.Status == AviatorBetStatus.CashedOut), bet => Assert.True(bet.CashRate <= Crash));
    }

    /// <summary>🔴 A crash may only be seen when it comes: the table of a host that restarts mid-flight, and the one that told the round so far, say the same.</summary>
    [Fact]
    public void What_is_shown_in_the_air_is_the_flights_clock_alone_and_a_host_that_starts_mid_way_shows_the_same()
    {
        var told = Table();
        told.BetsOf(Open(OpensAt));
        for (var flown = 0L; flown < 20_000; flown += 250)
        {
            // The view of a live round has no crash to pass on; nor does the jackpot's mark change a guest.
            Assert.Equal(told.BetsOf(Flying(flown)), Table().BetsOf(Flying(flown) with { Jackpot = true }));
        }
    }

    [Fact]
    public void The_jackpot_takes_what_was_shown_staked_by_guest_and_nothing_is_decided_while_it_cannot_be_said()
    {
        var table = Table();
        Assert.Null(table.ShownToTheClose(1));

        var bets = table.BetsOf(Open(OpensAt.AddSeconds(1)) with { ClosesAt = OpensAt + ClassicRules.Schedule.Betting });
        var shown = table.BetsOf(Flying(0));
        Assert.True(bets.Count < shown.Count);
        var close = table.ShownToTheClose(1);
        Assert.NotNull(close);
        Assert.Equal(shown.Sum(bet => bet.Stake), close.VirtualStake);
        var names = close.NamesByGate[AviatorRoundStore.JackpotGate];
        Assert.Equal(
            shown.GroupBy(bet => bet.PlayerId).OrderBy(guest => guest.Key).Select(guest => new JackpotStake(guest.Key, $"name{guest.Key - 600}", guest.Sum(bet => bet.Stake))),
            names);
        // Another round than the one told: not known.
        Assert.Null(table.ShownToTheClose(2));

        // The names not read yet: nobody shown, no ask decided; read since, the round is drawn.
        var crowd = Crowd();
        var late = new AviatorClassicVirtualTable(crowd, AviatorOptions.Of(ClassicRules.GameId));
        Assert.Empty(late.BetsOf(Flying(0)));
        Assert.Null(late.ShownToTheClose(1));
        crowd.Know(Names(60));
        Assert.Equal(shown, late.BetsOf(Flying(0)));
        Assert.Equal(close.VirtualStake, late.ShownToTheClose(1)!.VirtualStake);
    }

    [Fact]
    public void Off_hidden_or_without_a_crowd_the_table_shows_nobody_and_the_pool_grows_by_the_players_alone()
    {
        var off = Table(Crowd(enabled: false));
        Assert.Empty(off.BetsOf(Flying(0)));
        Assert.Same(JackpotClose.Nothing, off.ShownToTheClose(1));

        // Hidden on the admin page; a portal whose crowd was never made. Both are known: the round's take-off goes on without guests.
        foreach (var crowd in new[] { Crowd(knobs: new FixedKnobs(Settings(visible: false))), Crowd() })
        {
            crowd.Know(crowd.Knobs is null ? [] : Names(60));
            var table = Table(crowd);
            Assert.Empty(table.BetsOf(Flying(0)));
            var close = table.ShownToTheClose(1)!;
            Assert.Equal(0, close.VirtualStake);
            Assert.Empty(close.NamesByGate);
        }

        // The page's share of guests that bet: none at 0 %.
        var still = Crowd(knobs: new FixedKnobs(Settings(visible: true, betPercent: 0)));
        still.Know(Names(60));
        Assert.NotEmpty(still.GuestsAt(OpensAt));
        Assert.Empty(Table(still).BetsOf(Flying(0)));
    }

    private static AviatorRoundView Open(DateTimeOffset clock) => new(
        1, 77_001, AviatorRoundStatus.Open, OpensAt, OpensAt + ClassicRules.Schedule.Betting, FlyingAt, 1_000, 3_000, 42, null, null, null, null, null, clock);

    private static AviatorRoundView Flying(long flownMs, bool down = false) =>
        Open(FlyingAt.AddMilliseconds(flownMs)) with { Status = AviatorRoundStatus.Closed, FlyingAt = FlyingAt, Down = down };

    private static AviatorClassicVirtualTable Table()
    {
        var crowd = Crowd();
        crowd.Know(Names(60));
        return Table(crowd);
    }

    private static AviatorClassicVirtualTable Table(AviatorClassicCrowd crowd) => new(crowd, AviatorOptions.Of(ClassicRules.GameId));

    // The regulars and the guests stand for their whole stint: as many at the table at any hour.
    private static AviatorClassicCrowd Crowd(bool enabled = true, IBotKnobs? knobs = null) => new(
        new AviatorClassicBotOptions { Enabled = enabled },
        CrowdUses.From(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [CrowdUses.ReserveKey] = "60",
                [$"{CrowdUses.UsesKey}:{ClassicRules.GameId}:Seats:Size"] = "8",
                [$"{CrowdUses.UsesKey}:{ClassicRules.GameId}:Seats:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
                [$"{CrowdUses.UsesKey}:{ClassicRules.GameId}:Guests:Size"] = "21",
                [$"{CrowdUses.UsesKey}:{ClassicRules.GameId}:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
            })
            .Build()),
        Vietnam,
        knobs);

    private static IReadOnlyList<AviatorCrowdName> Names(int count) =>
        [.. Enumerable.Range(1, count).Select(i => new AviatorCrowdName(600 + i, "name" + i.ToString(CultureInfo.InvariantCulture), DateTimeOffset.UnixEpoch))];

    private static BotGameSettings Settings(bool visible, short? betPercent = null) => new(
        ClassicRules.GameId, visible, new CrowdPlace(8, CrowdNames.StintMinutes), new CrowdPlace(21, CrowdNames.StintMinutes), CrowdDay.Shared, 0,
        BetPercent: betPercent);
}
