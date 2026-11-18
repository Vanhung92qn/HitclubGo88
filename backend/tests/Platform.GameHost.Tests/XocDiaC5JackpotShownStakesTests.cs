using System.Globalization;
using Games.XocDia.C5Jackpot;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Platform.Core.Time;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.XocDia.C5;
using Platform.GameHost.Games.XocDia.C5Jackpot;
using Platform.GameHost.Games.XocDia.C5Live;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.XocDia.C5;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xóc Đĩa Jackpot's (329) part of its real jackpot (the owner, 2026-11-18: shared as 305/306; the core's B2 and docs/THIET-KE-LIVE.md §5.14),
/// pure: what its virtual table tells the core of its guests as a round closes — every chip the page showed by then, one line a guest and gate;
/// none when the table shows no guest; "not known" for a round this host never drew —, every host drawing our round as it opens with no page
/// asking, and only the jackpot version telling the core anything.
/// </summary>
public sealed class XocDiaC5JackpotShownStakesTests
{
    private const short Jackpot = XocDiaC5JackpotRules.Id;

    private static readonly BusinessCalendar Vietnam = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    // 21:00 in Vietnam: the evening's peak, the table full.
    private static readonly DateTimeOffset Evening = new(2026, 11, 18, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public void At_close_the_core_is_told_every_chip_the_page_showed_one_line_a_guest_and_gate()
    {
        var (table, crowd) = Table(enabled: true);
        var round = Round(7, 1_794_960_230_423_778);
        Assert.Equal(Jackpot, table.GameId);
        Assert.NotNull(table.PlanOf(round));

        var shown = table.AtClose(round.SessionId);
        Assert.NotNull(shown);
        Assert.NotEmpty(shown);
        Assert.Equal(shown.Count, shown.Select(line => (line.GuestId, line.Gate)).Distinct().Count());
        var names = crowd.GuestsAt(round.OpensAt).ToDictionary(guest => guest.PlayerId, guest => guest.DisplayName);
        var gates = new XocDiaC5JackpotRules().Gates;
        Assert.All(shown, line =>
        {
            Assert.InRange(line.GuestId, 0, (1L << 53) - 1);
            Assert.Equal(names[line.GuestId], line.Name);
            Assert.Contains(line.Gate, gates);
            Assert.True(line.Amount > 0);
        });

        // Exactly what the page saw at our close: the totals on every gate and the number of guests who put chips down.
        var (totals, players) = table.ShownAt(round, round.ClosesAt);
        Assert.Equal(totals.Keys.Order(), shown.Select(line => line.Gate).Distinct().Order());
        foreach (var (gate, total) in totals)
        {
            Assert.Equal(total, shown.Where(line => line.Gate == gate).Sum(line => line.Amount));
        }

        Assert.Equal(players, shown.Select(line => line.GuestId).Distinct().Count());
    }

    [Fact]
    public void A_table_that_shows_no_guest_tells_none()
    {
        // Off: it never showed a guest.
        Assert.Empty(Table(enabled: false).Table.AtClose(1_794_960_230_423_778)!);

        // Hidden by the bot settings at the close: the pages show none, whatever was drawn before.
        var knobs = new TestKnobs(BotKnobsChatTests.Settings(Jackpot));
        var (table, _) = Table(enabled: true, knobs);
        var round = Round(7, 1_794_960_230_423_778);
        Assert.NotNull(table.Draw(round));
        Assert.NotEmpty(table.AtClose(round.SessionId)!);
        var hidden = Table(enabled: true, new TestKnobs(BotKnobsChatTests.Settings(Jackpot, visible: false))).Table;
        Assert.NotNull(hidden.Draw(round));
        Assert.Null(hidden.PlanOf(round));
        Assert.Empty(hidden.AtClose(round.SessionId)!);
    }

    [Fact]
    public void A_round_this_host_never_drew_is_not_known()
    {
        var (table, _) = Table(enabled: true);
        Assert.Null(table.AtClose(1_794_960_230_423_778));

        // The plans of the newest rounds are kept; an old one is not known any more.
        for (var i = 0; i <= XocDiaC5VirtualTable<XocDiaC5Jackpot>.PlansKept; i++)
        {
            table.Draw(Round(100 + i, 3_000_000 + i));
        }

        Assert.Null(table.AtClose(3_000_000));
        Assert.NotNull(table.AtClose(3_000_000 + XocDiaC5VirtualTable<XocDiaC5Jackpot>.PlansKept));

        // A host that has not read the crowd's names, or not its bot settings, draws nothing — no round kept without its guests — and says so.
        var round = Round(7, 1_794_960_230_423_778);
        var (unread, unreadCrowd) = Table(enabled: true, know: false);
        Assert.Null(unread.Draw(round));
        Assert.Null(unread.AtClose(round.SessionId));
        unreadCrowd.Know(Names());
        Assert.NotNull(unread.Draw(round));
        Assert.Equal(table.Draw(round)!.Bets, unread.Draw(round)!.Bets);

        var (unknown, _) = Table(enabled: true, uses: CrowdUses.Unknown);
        Assert.Null(unknown.Draw(round));
        Assert.Null(unknown.AtClose(round.SessionId));
    }

    [Fact]
    public void Every_host_draws_our_round_as_it_opens_with_no_page_asking()
    {
        var round = Round(7, 1_794_960_230_423_778);
        var view = new LiveTableView(
            3,
            new LiveTableRead(Jackpot, new LiveDealerRound(round.SessionId, false, round.ClosesAt.AddSeconds(3), "NATHY", null, null, null), round,
                new Dictionary<short, long>(), 0, new Dictionary<short, int>()),
            []);

        // The host holding the lease: no page, no chat — only its follower looked at the table.
        var (lease, _) = Table(enabled: true);
        XocDiaC5GuestFollower<XocDiaC5Jackpot>.Follow(lease, view);
        var told = lease.AtClose(round.SessionId);
        Assert.NotNull(told);
        Assert.NotEmpty(told);

        // What a page on another host was shown of the same round: the very same chips.
        var (other, _) = Table(enabled: true);
        Assert.NotNull(other.PlanOf(round));
        Assert.Equal(other.AtClose(round.SessionId), told);

        // No round of ours on the table: nothing drawn.
        var (idle, _) = Table(enabled: true);
        XocDiaC5GuestFollower<XocDiaC5Jackpot>.Follow(idle, view with { Table = view.Table with { Round = null } });
        XocDiaC5GuestFollower<XocDiaC5Jackpot>.Follow(idle, null);
        Assert.Null(idle.AtClose(round.SessionId));
    }

    [Fact]
    public void Only_the_jackpot_version_tells_the_core_its_guests_and_follows_its_rounds()
    {
        var jackpot = new ServiceCollection().AddXocDiaC5Jackpot();
        Assert.Single(jackpot, service => service.ServiceType == typeof(ILiveShownStakes));
        Assert.Single(jackpot, service => service.ServiceType == typeof(IHostedService)
            && service.ImplementationType == typeof(XocDiaC5GuestFollower<XocDiaC5Jackpot>));

        // Techplay (321) has no jackpot: nothing for the core, no follower.
        var techplay = new ServiceCollection().AddXocDiaC5Live();
        Assert.DoesNotContain(techplay, service => service.ServiceType == typeof(ILiveShownStakes));
        Assert.DoesNotContain(techplay, service => service.ImplementationType?.IsGenericType == true
            && service.ImplementationType.GetGenericTypeDefinition() == typeof(XocDiaC5GuestFollower<>));
    }

    private static LiveBetRoundRecord Round(long id, long sessionId) =>
        new(id, Jackpot, sessionId, LiveBetRoundStatus.Open, Evening, Evening.AddSeconds(40), Evening.AddSeconds(43), null, null, null, null, null);

    private static IReadOnlyList<XocDiaC5CrowdName> Names() =>
        [.. Enumerable.Range(1, 1_000).Select(i => new XocDiaC5CrowdName(5_000 + i, DateTimeOffset.UnixEpoch, "khách " + i.ToString(CultureInfo.InvariantCulture)))];

    private static (XocDiaC5VirtualTable<XocDiaC5Jackpot> Table, XocDiaC5Crowd<XocDiaC5Jackpot> Crowd) Table(
        bool enabled, TestKnobs? knobs = null, bool know = true, CrowdTimeline? uses = null)
    {
        uses ??= CrowdUses.From(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [CrowdUses.ReserveKey] = "400",
                [$"{CrowdUses.UsesKey}:{Jackpot}:Guests:Size"] = "60",
                [$"{CrowdUses.UsesKey}:{Jackpot}:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
            })
            .Build());
        var crowd = new XocDiaC5Crowd<XocDiaC5Jackpot>(new XocDiaC5BotOptions<XocDiaC5Jackpot> { Enabled = enabled }, uses, Vietnam);
        if (know)
        {
            crowd.Know(Names());
        }

        return (new XocDiaC5VirtualTable<XocDiaC5Jackpot>(crowd, knobs), crowd);
    }
}
