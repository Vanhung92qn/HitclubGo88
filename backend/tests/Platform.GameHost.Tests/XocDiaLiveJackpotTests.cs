using System.Globalization;
using Games.XocDia.Live;
using Microsoft.Extensions.Configuration;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.XocDia.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.XocDia.Live;
using Platform.Protocol.XocDia.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xóc Đĩa Live's part of Sunwin's jackpot (docs/THIET-KE-XOC-DIA-LIVE.md §9.1; the core's §5.14), pure: what the virtual table tells the core
/// of its guests as a round closes — every chip it showed, one line a guest and gate, nothing when it never showed a guest, "not known" when
/// this host drew no plan for the round —, and what the pages are told of a pop the core decided.
/// </summary>
public sealed class XocDiaLiveJackpotTests
{
    private static readonly BusinessCalendar Vietnam = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    // 21:00 in Vietnam: the evening's peak, the table full.
    private static readonly DateTimeOffset Evening = new(2026, 11, 13, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public void At_close_the_core_is_told_every_chip_the_table_showed_one_line_a_guest_and_gate()
    {
        var table = Table(enabled: true);
        var round = Round(7, 2_585_954);
        var plan = table.RoundOf(round)!;
        var shown = table.AtClose(round.SessionId);

        Assert.NotNull(shown);
        Assert.NotEmpty(shown);
        Assert.Equal(shown.Count, shown.Select(line => (line.GuestId, line.Gate)).Distinct().Count());
        Assert.All(shown, line => Assert.True(line.GuestId >= 0 && line.Amount > 0 && line.Name.Length > 0 && new XocDiaLiveRules().Gates.Contains(line.Gate)));

        // Exactly what the page saw at our close: the plan's totals on every gate, all its chips down by then.
        var atClose = plan.ShownAt(round.ClosesAt - round.OpensAt);
        Assert.Equal(atClose.Totals.Values.Sum(), plan.Bets.Sum(bet => bet.Amount));
        foreach (var (gate, total) in atClose.Totals)
        {
            Assert.Equal(total, shown.Where(line => line.Gate == gate).Sum(line => line.Amount));
        }

        Assert.Equal(atClose.Players, shown.Select(line => line.GuestId).Distinct().Count());
    }

    [Fact]
    public void A_table_off_showed_nobody_and_a_round_this_host_never_planned_is_not_known()
    {
        Assert.Empty(Table(enabled: false).AtClose(2_585_954)!);

        var table = Table(enabled: true);
        Assert.Null(table.AtClose(2_585_954));

        // The plans of the newest rounds are kept; an old one is not known any more.
        for (var i = 0; i <= XocDiaLiveVirtualTable.PlansKept; i++)
        {
            table.RoundOf(Round(100 + i, 3_000_000 + i));
        }

        Assert.Null(table.AtClose(3_000_000));
        Assert.NotNull(table.AtClose(3_000_000 + XocDiaLiveVirtualTable.PlansKept));
    }

    [Fact]
    public void Every_page_plays_a_pop_shared_on_our_table_and_each_winner_is_told_its_own_share()
    {
        // A guest whose number is a player's comes first: its share is never told to that player.
        LiveJackpotShare[] shares = [new(false, 11, "khách", 2_000, 500_000), new(true, 11, "An", 1_000, 250_000), new(true, 12, "Bình", 1_000, 250_000)];
        var pop = Pop(LiveJackpotReason.Shared, staked: 4_000, paid: 500_000, shares);

        Assert.Equal(4_000, XocDiaLiveNarrator.PlayedJackpot(pop));
        Assert.Equal(250_000, XocDiaLiveNarrator.ShareOf(pop, 11)); // the player's, not the guest of the same number
        Assert.Null(XocDiaLiveNarrator.ShareOf(pop, 13));

        // Not shared at our table: nothing plays, nobody is told a share.
        foreach (var reason in new[] { LiveJackpotReason.RoundVoided, LiveJackpotReason.NoAmount, LiveJackpotReason.AmountsDisagree,
                     LiveJackpotReason.GuestsUnknown, LiveJackpotReason.Nobody, LiveJackpotReason.EscrowShort })
        {
            var notShared = Pop(reason, staked: 4_000, paid: 0, shares);
            Assert.Equal(0, XocDiaLiveNarrator.PlayedJackpot(notShared));
            Assert.Null(XocDiaLiveNarrator.ShareOf(notShared, 11));
        }

        Assert.Equal(0, XocDiaLiveNarrator.PlayedJackpot(null));
        Assert.Equal(0, XocDiaLiveNarrator.JackpotOf(null));
    }

    /// <summary>XocDiaLiveStreamJackpotHistoryView.ts:97-131: its round, when, its amount, the slot, and who won something.</summary>
    [Fact]
    public void A_pop_reads_in_the_history_as_it_was_with_its_winners_and_no_amount_made_up()
    {
        var pop = Pop(LiveJackpotReason.Shared, staked: 4_000, paid: 250_000,
            [new(true, 11, "An", 1_000, 250_000), new(false, 21, "khách", 3_000, 750_000), new(true, 12, "Bình", 1, 0)]);
        var shown = XocDiaLiveJackpotHistoryCommand.PopOf(pop);
        Assert.Equal((2_585_954L, 1_000_000L, "3,3,3,3", Evening), (shown.SessionId, shown.Value, shown.Slot, shown.At));
        Assert.Equal([new XocDiaLiveJackpotShare("An", 250_000, 1_000), new XocDiaLiveJackpotShare("khách", 750_000, 3_000)], shown.Shares);

        Assert.Equal(0, XocDiaLiveJackpotHistoryCommand.PopOf(pop with { Jackpot = null, Reason = LiveJackpotReason.NoAmount, Shares = [] }).Value);
    }

    private static LiveJackpotPop Pop(LiveJackpotReason reason, long staked, long paid, IReadOnlyList<LiveJackpotShare> shares) =>
        new(306, 2_585_954, 7, [(short)XocDiaLiveGate.WhiteX3], "2", "3,3,3,3", 1_000_000, staked, paid, reason, Evening, shares);

    private static LiveBetRoundRecord Round(long id, long sessionId) =>
        new(id, 306, sessionId, LiveBetRoundStatus.Open, Evening, Evening.AddSeconds(40), Evening.AddSeconds(43), null, null, null, null, null);

    private static XocDiaLiveVirtualTable Table(bool enabled)
    {
        var uses = CrowdUses.From(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [CrowdUses.ReserveKey] = "400",
                [$"{CrowdUses.UsesKey}:306:Guests:Size"] = "60",
                [$"{CrowdUses.UsesKey}:306:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
            })
            .Build());
        var crowd = new XocDiaLiveCrowd(new XocDiaLiveBotOptions { Enabled = enabled }, uses, Vietnam);
        crowd.Know([.. Enumerable.Range(1, 1_000).Select(i => new XocDiaLiveCrowdName(5_000 + i, DateTimeOffset.UnixEpoch, "khách " + i.ToString(CultureInfo.InvariantCulture)))]);
        return new XocDiaLiveVirtualTable(crowd);
    }
}
