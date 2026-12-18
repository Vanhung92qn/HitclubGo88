using System.Globalization;
using Games.XocDia;
using Microsoft.Extensions.Configuration;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.XocDia;
using Platform.GameHost.Games.XocDia.SevenGates;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.XocDia;
using Platform.Protocol.XocDia.SevenGates;

namespace Platform.GameHost.Tests;

/// <summary>
/// 2009's virtual table at the six tables (docs/THIET-KE-XOC-DIA.md §12), built here switched on: its host keeps it off until 2009
/// has a crowd curve and guests' lines of its own (XocDiaSevenGatesHosting). Off — or with no crowd name set aside for 2009 — every
/// table is only its players; on, its guests are the crowd names 2009 holds — never one another game holds — one table each, with
/// money of the table's band in tenths of its stake, the eight seats full at any hour; their clicks are the table's chips on its
/// seven gates, the crowd's money whole stakes; a guest is paid gross on the round's own coins, once, or refunded, once.
/// </summary>
public sealed class XocDiaSevenGatesVirtualTableTests
{
    /// <summary>21:00 in Vietnam: the evening peak.</summary>
    private static readonly DateTimeOffset Peak = new(2026, 10, 15, 14, 0, 0, TimeSpan.Zero);

    /// <summary>05:00 in Vietnam: the quietest hour.</summary>
    private static readonly DateTimeOffset Quiet = new(2026, 10, 15, 22, 0, 0, TimeSpan.Zero);

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
    private static readonly TimeSpan RoundLength = TimeSpan.FromSeconds(31);
    private static readonly XocDiaSevenGatesOptions Options = XocDiaSevenGatesOptions.For(XocDiaSevenGatesHosting.Version);
    private static readonly CrowdUses Uses = UsesOf(3_000);

    [Fact]
    public void Off_or_with_no_names_set_aside_for_2009_the_tables_have_only_their_players()
    {
        var table = Table(enabled: false);
        var round = Round(1, 0, Peak);
        table.Begin(0, round, Peak, []);

        Assert.False(table.Enabled);
        Assert.Empty(table.Guests(0));
        Assert.Same(XocDiaShownBets.None, table.Take(0, round, round.Times.Closes));
        var players = new Dictionary<int, long> { [2] = 500 };
        Assert.Same(players, table.Totals(0, players));

        // On with another game's names only: 2009 has none of its own, and shows none another game shows.
        var otherOnly = CrowdUses.From(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = "3000",
            [$"Crowd:Uses:{OtherGame}:Seats:Size"] = "74",
            [$"Crowd:Uses:{OtherGame}:Guests:Size"] = "91",
        }).Build());
        Assert.False(new XocDiaSevenGatesVirtualTable(Options, true, otherOnly, Calendar).Enabled);
        Assert.False(new XocDiaSevenGatesVirtualTable(Options, true, CrowdUses.None, Calendar).Enabled);
    }

    /// <summary>One name in one place at a time: the six tables' guests, whose rounds open together, are names 2009 holds — none another game holds — and none at two tables.</summary>
    [Fact]
    public void Only_names_2009_holds_are_guests_each_at_one_table_never_another_games()
    {
        var table = Table();
        for (var k = 0; k < 40; k++)
        {
            var opens = Peak + (RoundLength * k);
            var seen = new List<long>();
            for (var index = 0; index < 6; index++)
            {
                table.Begin(index, Round((k * 6L) + index + 1, index, opens), opens, []);
                seen.AddRange(table.Guests(index).Select(guest => guest.Guest.PlayerId));
            }

            Assert.NotEmpty(seen);
            Assert.Equal(seen.Count, seen.Distinct().Count());
            Assert.All(seen, id => Assert.Equal(Options.GameId, CrowdNames.HeldBy(id, opens, Uses, Calendar)?.GameId));
        }
    }

    [Fact]
    public void A_guest_comes_with_money_of_its_tables_band_in_tenths_of_its_stake()
    {
        for (var index = 0; index < 6; index++)
        {
            var stake = XocDiaSevenGatesWire.Stakes[index];
            List<long> money = [.. Enumerable.Range(1, 5_000).Select(id => XocDiaSevenGatesVirtualTable.GuestMoney(index, id))];

            Assert.All(money, value => Assert.InRange(value, 50 * stake, 2_000 * stake));
            Assert.All(money, value => Assert.Equal(0, value % (stake / 10)));
            Assert.InRange(money.Order().ElementAt(money.Count / 2), 150 * stake, 260 * stake);
            Assert.True(money.Count(value => value == 50 * stake || value == 2_000 * stake) < money.Count / 500, "money heaps on the band's bounds");
        }
    }

    /// <summary>Twenty regulars a table, whatever the hour: its eight seats are full at the quietest hour, a player's or not.</summary>
    [Fact]
    public void Every_tables_eight_seats_are_full_at_the_quietest_hour()
    {
        var table = Table();
        for (var k = 0; k < 120; k++)
        {
            var opens = Quiet + (RoundLength * k);
            for (var index = 0; index < 6; index++)
            {
                table.Begin(index, Round((k * 6L) + index + 1, index, opens), opens, []);
                Assert.True(table.Guests(index).Count >= XocDiaSevenGatesWire.SeatsShown, $"table {index} at {opens:HH:mm:ss}: {table.Guests(index).Count} guests");
            }
        }
    }

    /// <summary>What the table shows bet: a guest's click is one of the table's chips, the crowd's money whole stakes — on the seven gates alone.</summary>
    [Fact]
    public void The_guests_click_the_tables_chips_and_the_crowd_bets_whole_stakes_on_its_seven_gates()
    {
        var table = Table();
        var clicks = 0;
        for (var k = 0; k < 30; k++)
        {
            var opens = Peak + (RoundLength * k);
            for (var index = 0; index < 6; index++)
            {
                var options = Options.Of(index);
                var round = Round((k * 6L) + index + 1, index, opens);
                table.Begin(index, round, opens, []);
                var shown = new List<XocDiaShownBets>();
                for (var at = round.Times.BettingStarts; at < round.Times.Closes; at += TimeSpan.FromMilliseconds(700))
                {
                    shown.Add(table.Take(index, round, at));
                }

                shown.Add(table.Close(index, round.Id));
                foreach (var bets in shown)
                {
                    Assert.All(bets.Guests, click => Assert.Contains(click.Amount, options.Chips));
                    Assert.All(bets.Guests, click => Assert.InRange(click.GateId, 0, Gates.Count - 1));
                    Assert.All(bets.Crowd, gate => Assert.InRange(gate.Key, 0, Gates.Count - 1));
                    Assert.All(bets.Crowd, gate => Assert.True(gate.Value >= options.Stake && gate.Value % options.Stake == 0, $"{gate.Value} at {options.Stake}"));
                    clicks += bets.Guests.Count;
                }

                // Every gate the table shows gets the crowd's money each round.
                Assert.Equal(Gates.Count, shown.SelectMany(bets => bets.Crowd.Keys).Distinct().Count());
            }
        }

        Assert.True(clicks > 0, "the seated guests clicked");
    }

    /// <summary>A guest that clicked is paid what its clicks won on the round's own coins, its stake included, once; a refund gives its stakes back, once.</summary>
    [Fact]
    public void A_guest_is_paid_gross_on_the_rounds_coins_once_and_refunded_once()
    {
        var table = Table();
        var paid = 0;
        for (var k = 0; k < 20; k++)
        {
            var opens = Peak + (RoundLength * k);
            var white = k % 5;
            var round = Round(k + 1, 0, opens, [.. Enumerable.Range(0, 4).Select(coin => coin < white ? CoinFace.White : CoinFace.Red)]);
            table.Begin(0, round, opens, []);
            table.Close(0, round.Id);
            var stakes = table.Stakes(0, round.Id);
            var before = table.Guests(0).ToDictionary(guest => guest.Guest.PlayerId, guest => guest.Money);
            if (k % 4 == 3)
            {
                table.Refunded(0, round.Id);
                table.Refunded(0, round.Id);
                foreach (var (guest, gates) in stakes)
                {
                    Assert.Equal(Math.Min(XocDiaSevenGatesVirtualShape.Of(0).MostMoney, before[guest] + gates.Values.Sum()), table.MoneyOf(0, guest));
                }

                Assert.Empty(table.Paid(0, round));
                continue;
            }

            var outcomes = table.Paid(0, round);
            Assert.Empty(table.Paid(0, round));
            foreach (var outcome in outcomes)
            {
                var bets = stakes[outcome.PlayerId].OrderBy(gate => gate.Key).Select(gate => new PlacedBet(gate.Key + 1, outcome.PlayerId, gate.Key, gate.Value)).ToList();
                var expected = RoundRules.Settle(bets, round.Draw.Coins).Players.Single();
                Assert.Equal((expected.Stake, expected.Returned), (outcome.Stake, outcome.Returned));
                Assert.Equal(Math.Min(XocDiaSevenGatesVirtualShape.Of(0).MostMoney, before[outcome.PlayerId] + outcome.Returned), table.MoneyOf(0, outcome.PlayerId));
                paid++;
            }
        }

        Assert.True(paid > 0, "guests were paid");
    }

    /// <summary>
    /// The proposals add up: the version's names are its tables' — 120 regulars, 63 standing at the peak — and a table never holds more
    /// than 50; the four house rooms hold no guest yet (their numbers come with their bots).
    /// </summary>
    [Fact]
    public void The_proposed_numbers_size_the_versions_crowd_names()
    {
        Assert.Equal(120, XocDiaSevenGatesVirtualShape.SeatNames);
        Assert.Equal(63, XocDiaSevenGatesVirtualShape.StandingAtPeak);
        Assert.Equal(183, XocDiaSevenGatesVirtualShape.GuestsAtPeak);
        Assert.Equal(XocDiaSevenGatesWire.Rooms, XocDiaSevenGatesVirtualShape.GuestsAtPeakByTable.Count);
        Assert.All(
            XocDiaSevenGatesVirtualShape.GuestsAtPeakByTable.Take(XocDiaSevenGatesWire.FirstHouseRoom),
            guests => Assert.InRange(guests, XocDiaSevenGatesVirtualShape.RegularsPerTable, XocDiaSevenGatesWire.PlayersAtMost - 10));
        Assert.All(XocDiaSevenGatesVirtualShape.GuestsAtPeakByTable.Skip(XocDiaSevenGatesWire.FirstHouseRoom), guests => Assert.Equal(0, guests));
    }

    /// <summary>Another game whose names the crowd sets aside beside 2009's: Xóc Đĩa Techplay's, standing guests among them.</summary>
    private const int OtherGame = 321;

    private static CrowdUses UsesOf(int reserve) => CrowdUses.From(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = reserve.ToString(CultureInfo.InvariantCulture),
            // Another game's: 2009's must never be among them.
            [$"Crowd:Uses:{OtherGame}:Seats:Size"] = "74",
            [$"Crowd:Uses:{OtherGame}:Seats:StayMinutes"] = "5",
            [$"Crowd:Uses:{OtherGame}:Guests:Size"] = "91",
            [$"Crowd:Uses:{OtherGame}:Guests:StayMinutes"] = "4",
            // 2009's seats alone: it has no audience curve (CrowdDay), so no standing guest.
            ["Crowd:Uses:2009:Seats:Size"] = XocDiaSevenGatesVirtualShape.SeatNames.ToString(CultureInfo.InvariantCulture),
            ["Crowd:Uses:2009:Seats:StayMinutes"] = "5",
        })
        .Build());

    private static XocDiaSevenGatesVirtualTable Table(bool enabled = true)
    {
        var table = new XocDiaSevenGatesVirtualTable(Options, enabled, Uses, Calendar);
        table.Roster([.. Enumerable.Range(1, 3_000).Select(id => new XocDiaCrowdName(id, Peak.AddDays(-1), $"name{id}"))]);
        return table;
    }

    private static XocDiaRoundRecord Round(long id, int table, DateTimeOffset opens, params CoinFace[] faces)
    {
        var coins = faces.Length == 4 ? new Coins(faces[0], faces[1], faces[2], faces[3]) : new Coins(CoinFace.Red, CoinFace.White, CoinFace.Red, CoinFace.Red);
        return new XocDiaRoundRecord(
            id, (short)table, 1, XocDiaRoundStatus.Open, XocDiaSevenGatesWire.Stakes[table], XocDiaSevenGatesOptions.Rounds.TimesFrom(opens), null, null, null,
            new RoundDraw(coins, new string('a', Commitment.KeyLength)));
    }
}
