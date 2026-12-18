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
/// 2009's virtual table (docs/cong/go88/HOP-DONG-XOC-DIA.md §4.2; the owner's ticket of 2026-12-18, step D), built here switched on. Off —
/// or with no crowd name set aside for 2009 — every room is only its players; on, its guests are the crowd names 2009 holds — never one
/// another game holds — one house room each, none at the six players' tables, as many at the peak as the owner counted (Long 18, Hổ 10,
/// Sư 12, Phụng 567) and the regulars at the quietest hour, with money of the room's band in hundreds; their clicks are the room's chips
/// on its seven gates, the crowd's money whole thousands; nobody standing is richer than a seat; a guest is paid gross on the round's own
/// coins, once, or refunded, once.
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
    private static readonly CrowdUses Uses = UsesOf(Names);

    /// <summary>The crowd's names: enough for 2009's 32 regulars and 575 standing guests at the peak beside another game's.</summary>
    private const int Names = 6_000;

    /// <summary>The house rooms: Long, Hổ, Sư, Phụng.</summary>
    private static readonly int[] HouseRooms = [.. Enumerable.Range(XocDiaSevenGatesWire.FirstHouseRoom, XocDiaSevenGatesWire.HouseRooms)];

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
            [CrowdUses.ReserveKey] = Names.ToString(CultureInfo.InvariantCulture),
            [$"Crowd:Uses:{OtherGame}:Seats:Size"] = "74",
            [$"Crowd:Uses:{OtherGame}:Guests:Size"] = "91",
        }).Build());
        Assert.False(new XocDiaSevenGatesVirtualTable(Options, true, otherOnly, Calendar).Enabled);
        Assert.False(new XocDiaSevenGatesVirtualTable(Options, true, CrowdUses.None, Calendar).Enabled);
    }

    /// <summary>
    /// One name in one place at a time: the ten rooms' guests, whose rounds open together, are names 2009 holds — none another game holds —,
    /// none in two rooms, and none at a players' table.
    /// </summary>
    [Fact]
    public void Only_names_2009_holds_are_guests_each_in_one_house_room_none_at_the_players_tables()
    {
        var table = Table();
        for (var k = 0; k < 40; k++)
        {
            var opens = Peak + (RoundLength * k);
            var seen = new List<long>();
            for (var index = 0; index < XocDiaSevenGatesWire.Rooms; index++)
            {
                table.Begin(index, Round((k * 10L) + index + 1, index, opens), opens, []);
                var guests = table.Guests(index).Select(guest => guest.Guest.PlayerId).ToList();
                if (index < XocDiaSevenGatesWire.FirstHouseRoom)
                {
                    Assert.Empty(guests);
                }

                seen.AddRange(guests);
            }

            Assert.NotEmpty(seen);
            Assert.Equal(seen.Count, seen.Distinct().Count());
            Assert.All(seen, id => Assert.Equal(Options.GameId, CrowdNames.HeldBy(id, opens, Uses, Calendar)?.GameId));
        }
    }

    /// <summary>Long, Hổ and Sư's guests hold 1–20 million, around 4; Phụng's 5–200 million, around 50 — whole hundreds, never heaped on a bound.</summary>
    [Fact]
    public void A_guest_comes_with_money_of_its_rooms_band_in_whole_hundreds()
    {
        foreach (var index in HouseRooms)
        {
            var shape = XocDiaSevenGatesVirtualShape.Of(index);
            var (least, most, median) = index == XocDiaSevenGatesWire.RoomOf(XocDiaSevenGatesHouse.Phoenix)
                ? (5_000_000L, 200_000_000L, 50_000_000L)
                : (1_000_000L, 20_000_000L, 4_000_000L);
            List<long> money = [.. Enumerable.Range(1, 5_000).Select(id => XocDiaSevenGatesVirtualTable.GuestMoney(index, id))];

            Assert.Equal((least, most, median), (shape.LeastMoney, shape.MostMoney, shape.MoneyMedian));
            Assert.All(money, value => Assert.InRange(value, least, most));
            Assert.All(money, value => Assert.Equal(0, value % 100));
            Assert.InRange(money.Order().ElementAt(money.Count / 2), median * 3 / 4, median * 5 / 4);
            Assert.True(money.Count(value => value == least || value == most) < money.Count / 500, "money heaps on the band's bounds");
        }
    }

    /// <summary>
    /// The owner's count (Q-B1): at the evening peak each house room holds about Long 18, Hổ 10, Sư 12, Phụng 567 people; at the quietest hour
    /// (the day at 28 %) about its eight regulars and 28 % of its standing guests. A name's room is drawn from its id, so a room's count
    /// wanders — the mean over the hour on a week of days is what is held.
    /// </summary>
    [Fact]
    public void The_house_rooms_hold_the_owners_count_at_the_peak_and_their_regulars_when_quiet()
    {
        foreach (var (at, day) in new[] { (Peak, 1.0), (Quiet, 0.28) })
        {
            var table = Table();
            var counts = HouseRooms.ToDictionary(room => room, _ => new List<int>());
            // The hour on seven days, a round every five minutes: a name's room is drawn again each stint (20 minutes).
            for (var k = 0; k < 7 * 12; k++)
            {
                var opens = at + TimeSpan.FromDays(k / 12) + TimeSpan.FromMinutes(5 * (k % 12));
                for (var index = 0; index < XocDiaSevenGatesWire.Rooms; index++)
                {
                    table.Begin(index, Round((k * 10L) + index + 1, index, opens), opens, []);
                }

                foreach (var room in HouseRooms)
                {
                    counts[room].Add(table.Guests(room).Count);
                }
            }

            foreach (var room in HouseRooms)
            {
                var expected = XocDiaSevenGatesVirtualShape.RegularsOf(room) + (XocDiaSevenGatesVirtualShape.StandingAtPeakOf(room) * day);
                var tolerance = room == XocDiaSevenGatesWire.RoomOf(XocDiaSevenGatesHouse.Phoenix) ? 0.1 : 0.25;
                Assert.InRange(counts[room].Average(), expected * (1 - tolerance), expected * (1 + tolerance));
            }
        }
    }

    /// <summary>
    /// What a house room shows bet: a guest's click is one of the room's chips, the crowd's money whole thousands — on the seven gates alone; and
    /// nobody standing is richer than a seat — its eight richest, whose clicks never take them below the richest left standing.
    /// </summary>
    [Fact]
    public void The_guests_click_the_rooms_chips_the_crowd_bets_whole_thousands_and_nobody_standing_is_richer_than_a_seat()
    {
        var table = Table();
        var clicks = 0;
        for (var k = 0; k < 30; k++)
        {
            var opens = Peak + (RoundLength * k);
            foreach (var index in HouseRooms)
            {
                var options = Options.Of(index);
                var round = Round((k * 10L) + index + 1, index, opens);
                table.Begin(index, round, opens, []);
                var begun = table.Guests(index);
                var seated = begun.Take(XocDiaSevenGatesWire.SeatsShown).Select(guest => guest.Guest.PlayerId).ToList();
                var richestStanding = begun.Skip(XocDiaSevenGatesWire.SeatsShown).Select(guest => guest.Money).DefaultIfEmpty(0).Max();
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

                // Every gate the room shows gets the crowd's money each round; the seats stay the richest.
                Assert.Equal(Gates.Count, shown.SelectMany(bets => bets.Crowd.Keys).Distinct().Count());
                Assert.All(seated, guest => Assert.True(table.MoneyOf(index, guest) >= richestStanding, $"room {index}: seat {guest} under {richestStanding}"));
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
        var room = XocDiaSevenGatesWire.RoomOf(XocDiaSevenGatesHouse.Phoenix);
        for (var k = 0; k < 20; k++)
        {
            var opens = Peak + (RoundLength * k);
            var white = k % 5;
            var round = Round(k + 1, room, opens, [.. Enumerable.Range(0, 4).Select(coin => coin < white ? CoinFace.White : CoinFace.Red)]);
            table.Begin(room, round, opens, []);
            table.Close(room, round.Id);
            var stakes = table.Stakes(room, round.Id);
            var before = table.Guests(room).ToDictionary(guest => guest.Guest.PlayerId, guest => guest.Money);
            if (k % 4 == 3)
            {
                table.Refunded(room, round.Id);
                table.Refunded(room, round.Id);
                foreach (var (guest, gates) in stakes)
                {
                    Assert.Equal(Math.Min(XocDiaSevenGatesVirtualShape.Of(room).MostMoney, before[guest] + gates.Values.Sum()), table.MoneyOf(room, guest));
                }

                Assert.Empty(table.Paid(room, round));
                continue;
            }

            var outcomes = table.Paid(room, round);
            Assert.Empty(table.Paid(room, round));
            foreach (var outcome in outcomes)
            {
                var bets = stakes[outcome.PlayerId].OrderBy(gate => gate.Key).Select(gate => new PlacedBet(gate.Key + 1, outcome.PlayerId, gate.Key, gate.Value)).ToList();
                var expected = RoundRules.Settle(bets, round.Draw.Coins).Players.Single();
                Assert.Equal((expected.Stake, expected.Returned), (outcome.Stake, outcome.Returned));
                Assert.Equal(Math.Min(XocDiaSevenGatesVirtualShape.Of(room).MostMoney, before[outcome.PlayerId] + outcome.Returned), table.MoneyOf(room, outcome.PlayerId));
                paid++;
            }
        }

        Assert.True(paid > 0, "guests were paid");
    }

    /// <summary>
    /// The numbers add up to the owner's count and to V802's row of 2009: 32 regulars (8 a house room) and 575 standing at the peak; the
    /// players' tables none.
    /// </summary>
    [Fact]
    public void The_numbers_size_the_versions_crowd_names_as_its_bot_settings_row()
    {
        Assert.Equal(32, XocDiaSevenGatesVirtualShape.SeatNames);
        Assert.Equal(575, XocDiaSevenGatesVirtualShape.StandingAtPeak);
        Assert.Equal(607, XocDiaSevenGatesVirtualShape.GuestsAtPeak);
        Assert.Equal([0, 0, 0, 0, 0, 0, 18, 10, 12, 567], XocDiaSevenGatesVirtualShape.GuestsAtPeakByTable);
        Assert.All(Enumerable.Range(0, XocDiaSevenGatesWire.FirstHouseRoom), table => Assert.Equal(0, XocDiaSevenGatesVirtualShape.RegularsOf(table)));
        Assert.All(HouseRooms, room => Assert.Equal(XocDiaSevenGatesWire.SeatsShown, XocDiaSevenGatesVirtualShape.RegularsOf(room)));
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
            // 2009's, as V802 sets them: 32 regulars for 10 minutes, 575 standing at the peak for 15.
            ["Crowd:Uses:2009:Seats:Size"] = XocDiaSevenGatesVirtualShape.SeatNames.ToString(CultureInfo.InvariantCulture),
            ["Crowd:Uses:2009:Seats:StayMinutes"] = "10",
            ["Crowd:Uses:2009:Guests:Size"] = XocDiaSevenGatesVirtualShape.StandingAtPeak.ToString(CultureInfo.InvariantCulture),
            ["Crowd:Uses:2009:Guests:StayMinutes"] = "15",
        })
        .Build());

    private static XocDiaSevenGatesVirtualTable Table(bool enabled = true)
    {
        var table = new XocDiaSevenGatesVirtualTable(Options, enabled, Uses, Calendar);
        table.Roster([.. Enumerable.Range(1, Names).Select(id => new XocDiaCrowdName(id, Peak.AddDays(-1), $"name{id}"))]);
        return table;
    }

    private static XocDiaRoundRecord Round(long id, int table, DateTimeOffset opens, params CoinFace[] faces)
    {
        var coins = faces.Length == 4 ? new Coins(faces[0], faces[1], faces[2], faces[3]) : new Coins(CoinFace.Red, CoinFace.White, CoinFace.Red, CoinFace.Red);
        return new XocDiaRoundRecord(
            id, (short)table, 1, XocDiaRoundStatus.Open, XocDiaSevenGatesVirtualShape.StakeOf(table), XocDiaSevenGatesOptions.Rounds.TimesFrom(opens), null, null, null,
            new RoundDraw(coins, new string('a', Commitment.KeyLength)));
    }
}
