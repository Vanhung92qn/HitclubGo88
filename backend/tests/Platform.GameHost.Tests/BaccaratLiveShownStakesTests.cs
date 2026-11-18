using System.Globalization;
using Microsoft.Extensions.Configuration;
using Platform.Core.Time;
using Platform.GameHost.Games.Baccarat.Live;
using Platform.Infrastructure.Games.Baccarat;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// What Baccarat Live's virtual table tells the core as our round closes (<see cref="ILiveShownStakes"/>; the owner, 2026-11-18: a Sunwin pop
/// on 324 is shared as 305/306's, among our players and the guests shown, by stake), pure: every chip the page showed, one line a guest and
/// gate with its name, drawn on the host though no page asked; none when the table is off or the round was drawn hidden; not known (null)
/// for a round this host never drew — nor one it could not draw yet, its crowd unread.
/// </summary>
public sealed class BaccaratLiveShownStakesTests
{
    private const short Game = global::Games.Baccarat.Live.BaccaratLiveRules.Id;
    private static readonly BusinessCalendar Vietnam = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
    private static readonly DateTimeOffset Opens = new(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_close_is_told_every_chip_the_page_showed_one_line_a_guest_and_gate_drawn_though_no_page_asked()
    {
        var crowd = Crowd();
        var table = new BaccaratLiveVirtualTable(crowd, new TestBotKnobs());
        var round = Round(id: 7, sessionId: 720_010);

        // Only the host's follower draws it: no page, no chat asked (the host holding the lease need not have one).
        table.Follow(round);
        var stakes = table.AtClose(720_010);

        Assert.Equal(Game, table.GameId);
        Assert.NotNull(stakes);
        Assert.NotEmpty(stakes);
        // The page at our close, and after it: the same money on each gate, the same people.
        var (atClose, players) = table.ShownAt(round, round.ClosesAt);
        Assert.Equal(
            atClose.OrderBy(gate => gate.Key).ToArray(),
            table.ShownAt(round with { Status = LiveBetRoundStatus.Closed }, round.ClosesAt).Totals.OrderBy(gate => gate.Key).ToArray());
        Assert.Equal(
            atClose.OrderBy(gate => gate.Key).ToArray(),
            stakes.GroupBy(stake => stake.Gate).Select(gate => KeyValuePair.Create(gate.Key, gate.Sum(stake => stake.Amount))).OrderBy(gate => gate.Key).ToArray());
        Assert.Equal(players, stakes.Select(stake => stake.GuestId).Distinct().Count());
        Assert.Equal(stakes.Count, stakes.Select(stake => (stake.GuestId, stake.Gate)).Distinct().Count());
        var names = crowd.GuestsAt(Opens).ToDictionary(guest => guest.PlayerId, guest => guest.DisplayName);
        Assert.All(stakes, stake =>
        {
            Assert.Equal(names[stake.GuestId], stake.Name);
            Assert.InRange(stake.Gate, (short)1, (short)5);
            Assert.True(stake.Amount > 0);
        });

        // One plan a round on this host: what the page asks after is what the close was told.
        Assert.Same(table.PlanOf(round), table.PlanOf(round));
        Assert.Equal(stakes, table.AtClose(720_010));
    }

    [Fact]
    public void Off_or_drawn_hidden_the_table_showed_nobody_and_the_players_share_the_pop()
    {
        var round = Round(id: 7, sessionId: 720_010);
        var off = new BaccaratLiveVirtualTable(new BaccaratLiveCrowd(new BaccaratLiveBotOptions { Enabled = false }, Uses(), Vietnam));
        off.Follow(round);
        Assert.Empty(off.AtClose(720_010)!);
        Assert.Empty(off.AtClose(1)!);

        var knobs = new TestBotKnobs();
        knobs.InForce[Game] = TestBotKnobs.Seed(Game) with { Visible = false };
        var hidden = new BaccaratLiveVirtualTable(Crowd(), knobs);
        hidden.Follow(round);
        Assert.Empty(hidden.PlanOf(round)!.Bets);
        Assert.Empty(hidden.AtClose(720_010)!);

        // Shown again: the round drawn hidden stays as the page saw it; the next one shows its guests.
        knobs.InForce[Game] = TestBotKnobs.Seed(Game);
        Assert.Empty(hidden.AtClose(720_010)!);
        hidden.Follow(Round(id: 8, sessionId: 720_011));
        Assert.NotEmpty(hidden.AtClose(720_011)!);
    }

    [Fact]
    public void A_round_this_host_never_drew_or_could_not_draw_yet_is_not_known()
    {
        var table = new BaccaratLiveVirtualTable(Crowd(), new TestBotKnobs());
        Assert.Null(table.AtClose(720_010));

        // Seen only once it no longer takes bets: never drawn at the close.
        table.Follow(Round(id: 7, sessionId: 720_010) with { Status = LiveBetRoundStatus.Closed });
        Assert.Null(table.AtClose(720_010));

        // The crowd's names not read yet, or the split's settings unknown: nothing drawn — not "nobody shown".
        var unread = new BaccaratLiveCrowd(new BaccaratLiveBotOptions { Enabled = true }, Uses(), Vietnam);
        var early = new BaccaratLiveVirtualTable(unread, new TestBotKnobs());
        early.Follow(Round(id: 7, sessionId: 720_010));
        Assert.Null(early.AtClose(720_010));
        Know(unread);
        early.Follow(Round(id: 7, sessionId: 720_010));
        Assert.NotEmpty(early.AtClose(720_010)!);

        var unsplit = new BaccaratLiveCrowd(new BaccaratLiveBotOptions { Enabled = true }, CrowdUses.Unknown, Vietnam);
        Know(unsplit);
        var unknown = new BaccaratLiveVirtualTable(unsplit, new TestBotKnobs());
        unknown.Follow(Round(id: 7, sessionId: 720_010));
        Assert.Null(unknown.AtClose(720_010));

        // The table remembers its last few rounds, no more.
        for (var i = 0; i <= BaccaratLiveVirtualTable.PlansKept; i++)
        {
            table.Follow(Round(id: 100 + i, sessionId: 730_000 + i));
        }

        Assert.Null(table.AtClose(730_000));
        Assert.NotNull(table.AtClose(730_000 + BaccaratLiveVirtualTable.PlansKept));
    }

    private static LiveBetRoundRecord Round(long id, long sessionId) =>
        new(id, Game, sessionId, LiveBetRoundStatus.Open, Opens, Opens.AddSeconds(27), Opens.AddSeconds(30), null, null, null, null, null);

    private static BaccaratLiveCrowd Crowd()
    {
        var crowd = new BaccaratLiveCrowd(new BaccaratLiveBotOptions { Enabled = true }, Uses(), Vietnam);
        Know(crowd);
        return crowd;
    }

    private static void Know(BaccaratLiveCrowd crowd) =>
        crowd.Know([.. Enumerable.Range(1, 1_000).Select(i => new BaccaratCrowdName(5_000 + i, "khách " + i.ToString(CultureInfo.InvariantCulture), DateTimeOffset.UnixEpoch))]);

    private static CrowdUses Uses() => CrowdUses.From(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = "400",
            [$"{CrowdUses.UsesKey}:324:Guests:Size"] = "60",
            [$"{CrowdUses.UsesKey}:324:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        })
        .Build());
}
