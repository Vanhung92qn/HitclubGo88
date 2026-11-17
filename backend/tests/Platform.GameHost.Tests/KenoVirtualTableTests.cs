using System.Globalization;
using Games.Keno;
using Microsoft.Extensions.Configuration;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Keno;
using Platform.Infrastructure.Games.Keno;
using Platform.Protocol.Keno;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Keno's virtual table (docs/THIET-KE-KENO.md §4.14) as the narrator drives it (<see cref="KenoNarrator"/>, its calls one by one) and as it is drawn
/// (<see cref="KenoVirtualPlan"/>): a round begun, its frames taken through the betting, closed at the lock, its wins worked out on the round's own
/// balls and paid back to the guests; the crowd's tickets counted on the "soi số" boxes. What a player socket sees of it end to end, and that nothing
/// of it reaches the database: KenoGatewayTests.
/// </summary>
public sealed class KenoVirtualTableTests
{
    private const long PlayerId = 9_000_001;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static readonly IReadOnlyList<int> Hot = [17, 3, 20, 33, 9];

    private static readonly IReadOnlyList<int> Balls = [38, 3, 26, 7, 11, 34, 15, 19, 22, 30];

    private static KenoVirtualRound Draw(long roundId, IReadOnlyList<KenoCrowdName> guests, double fullness, int seats, IReadOnlyList<int>? hot = null) =>
        KenoVirtualPlan.ForRound(roundId, RoundSchedule.Approved.Betting, KenoNarrator.BettingEvery, guests, fullness, seats, 0, GateLimits.Approved, hot ?? Hot, MoneyOf);

    /// <summary>
    /// 🔴 The crowd's tickets are named for a pop (docs/THIET-KE-KENO.md §4.15): each under one of the round's guests, drawn from the round's id among them
    /// in id order — the same on hosts whose players take different seats —; what the close takes is every frame's tickets with those names. No guest:
    /// the tickets stay the crowd's, and the close takes none.
    /// </summary>
    [Fact]
    public void The_crowds_tickets_are_named_alike_on_every_host_and_the_close_takes_them_all()
    {
        var guests = Names(40);
        var names = guests.ToDictionary(guest => guest.PlayerId, guest => guest.DisplayName);
        for (long roundId = 1; roundId <= 50; roundId++)
        {
            var here = Draw(roundId, guests, 1, 7);
            var there = Draw(roundId, guests, 1, 2);
            var shown = KenoVirtualPlan.ShownToTheClose(here);
            Assert.Equal(here.Frames.Sum(frame => frame.Tickets.Count), shown.Tickets.Count);
            Assert.Equal(
                shown.Tickets.Select(ticket => (ticket.PlayerId, ticket.DisplayName, ticket.Index, string.Join(',', ticket.Numbers), ticket.Amount)),
                KenoVirtualPlan.ShownToTheClose(there).Tickets.Select(ticket => (ticket.PlayerId, ticket.DisplayName, ticket.Index, string.Join(',', ticket.Numbers), ticket.Amount)));
            Assert.All(shown.Tickets, ticket => Assert.Equal(names[ticket.PlayerId], ticket.DisplayName));
            Assert.Equal(Enumerable.Range(1, shown.Tickets.Count), shown.Tickets.Select(ticket => ticket.Index));
        }

        // Spread over the guests, not heaped on a few: of 50 rounds' some 3,000 tickets, every one of the 40 names holds some.
        Assert.Equal(40, Enumerable.Range(1, 50).SelectMany(roundId => KenoVirtualPlan.ShownToTheClose(Draw(roundId, guests, 1, 7)).Tickets).Select(ticket => ticket.PlayerId).Distinct().Count());

        var nobody = Draw(7, [], 1, 0);
        Assert.All(nobody.Frames.SelectMany(frame => frame.Tickets), ticket => Assert.Equal(KenoNarration.CrowdBettor, ticket.PlayerId));
        Assert.Empty(KenoVirtualPlan.ShownToTheClose(nobody).Tickets);
    }

    [Fact]
    public void A_round_is_drawn_from_its_id_the_same_on_every_host()
    {
        var guests = Names(40);

        Assert.Equal(Text(Draw(17, guests, 1, 7)), Text(Draw(17, guests, 1, 7)));
        Assert.NotEqual(Text(Draw(17, guests, 1, 7)), Text(Draw(18, guests, 1, 7)));
    }

    /// <summary>
    /// 🔴 Every amount a whole number of thousands: it goes on the wire in hundredths and the chips are thousands, so one bad amount would stop the table's
    /// frames. The crowd is on every side and middle gate each round and on a few long shots; only the seated guests bet, each within its money above
    /// the richest left standing, within each gate's limit, never on both sides of a pair. The crowd's tickets are tickets: six or eight different
    /// balls of 1..40, each a price.
    /// </summary>
    [Fact]
    public void The_seated_bet_within_their_money_and_the_limits_never_both_sides_and_the_crowd_covers_what_it_should()
    {
        var guests = Names(40);
        const int Seats = 5;
        var richestFirst = guests.OrderByDescending(guest => MoneyOf(guest.PlayerId)).ThenBy(guest => guest.PlayerId).ToList();
        var floor = MoneyOf(richestFirst[Seats].PlayerId);
        var alwaysCovered = Enumerable.Range(1, 20).Where(gate => KenoVirtualShape.FamilyOf(gate) is KenoGateFamily.Side or KenoGateFamily.Middle).ToList();
        Assert.Equal(16, alwaysCovered.Count);
        var betting = 0;
        for (long roundId = 1; roundId <= 300; roundId++)
        {
            var round = Draw(roundId, guests, 1, Seats);
            Assert.Equal(KenoVirtualPlan.FramesOf(RoundSchedule.Approved.Betting, KenoNarrator.BettingEvery), round.Frames.Count);
            var crowd = round.Frames.SelectMany(frame => frame.Crowd).ToList();
            var gates = crowd.Select(flight => flight.Key).Distinct().ToList();
            Assert.All(alwaysCovered, gate => Assert.Contains(gate, gates));
            Assert.InRange(gates.Count(gate => KenoVirtualShape.FamilyOf(gate) == KenoGateFamily.LongShot), KenoVirtualShape.FewestLongShots, KenoVirtualShape.MostLongShots);
            Assert.All(crowd, flight => Assert.True(flight.Value > 0 && flight.Value % RoundRules.StakeUnit == 0 && Gates.IsValid(flight.Key), $"{flight.Key}:{flight.Value}"));

            var bets = round.Frames.SelectMany(frame => frame.Guests).ToList();
            Assert.Equal(Enumerable.Range(1, bets.Count).Select(i => (long)i), bets.Select(bet => bet.BetId));
            Assert.All(bets, bet => Assert.True(bet.Amount > 0 && bet.Amount % RoundRules.StakeUnit == 0 && Gates.IsValid(bet.GateId), $"{bet.GateId}:{bet.Amount}"));
            Assert.All(bets, bet => Assert.Contains(bet.PlayerId, richestFirst.Take(Seats).Select(guest => guest.PlayerId)));
            foreach (var guest in bets.GroupBy(bet => bet.PlayerId))
            {
                Assert.True(MoneyOf(guest.Key) - guest.Sum(bet => bet.Amount) >= floor, "a seat never bets below the richest standing");
                foreach (var (one, other) in new[] { (1, 2), (10, 11), (4, 5), (7, 8) })
                {
                    Assert.False(guest.Any(bet => bet.GateId == one) && guest.Any(bet => bet.GateId == other), "a seat follows one side");
                }

                Assert.All(guest.GroupBy(bet => bet.GateId), gate => Assert.True(gate.Sum(bet => bet.Amount) <= GateLimits.Approved.Of(gate.Key)));
            }

            var tickets = round.Frames.SelectMany(frame => frame.Tickets).ToList();
            Assert.Equal(Enumerable.Range(1, tickets.Count).Select(i => (long)i), tickets.Select(ticket => ticket.TicketId));
            Assert.All(tickets, ticket => Assert.True(
                richestFirst.Any(guest => guest.PlayerId == ticket.PlayerId) && ticket.Numbers.Count is 6 or 8 && ticket.Numbers.Distinct().Count() == ticket.Numbers.Count
                && ticket.Numbers.All(global::Games.Keno.Balls.IsBall) && ticket.Amount >= RoundRules.LeastTicket && ticket.Amount % RoundRules.StakeUnit == 0,
                string.Join(',', ticket.Numbers)));
            betting += bets.Count > 0 ? 1 : 0;

            // The frames take every amount the table shows: no refused unit, whatever the balls.
            var record = Round(roundId, KenoRoundStatus.Settled);
            var wins = KenoNarration.Wins(
                record,
                [],
                [],
                [.. richestFirst.Take(Seats).Select(guest => guest.PlayerId)],
                new KenoShownBets(bets, crowd.GroupBy(flight => flight.Key).ToDictionary(gate => gate.Key, gate => gate.Sum(flight => flight.Value)), tickets));
            Assert.NotNull(KenoFrames.Finish(1, roundId, KenoWire.TableId, 1, 2, KenoNarration.Reveal(record, null), wins, PlayerId));
        }

        Assert.InRange(betting, 250, 300);
    }

    /// <summary>
    /// At the peak, the crowd's money comes out around the design's ~55 M a round, its bulk on the side gates, and later frames hold more of it: the money
    /// ramps up to the close. The crowd buys about forty tickets of six and twenty-five of eight, their numbers leaning to the hot balls.
    /// </summary>
    [Fact]
    public void At_the_peak_the_crowds_money_and_tickets_are_the_designs_and_ramp_up_to_the_close()
    {
        var totals = new List<long>();
        var sides = new List<long>();
        var sixes = new List<int>();
        var eights = new List<int>();
        long early = 0;
        long late = 0;
        var onHot = 0;
        var numbers = 0;
        for (long roundId = 1; roundId <= 400; roundId++)
        {
            var round = Draw(roundId, [], 1, 0);
            var crowd = round.Frames.SelectMany(frame => frame.Crowd).ToList();
            totals.Add(crowd.Sum(flight => flight.Value));
            sides.Add(crowd.Where(flight => KenoVirtualShape.FamilyOf(flight.Key) == KenoGateFamily.Side).Sum(flight => flight.Value));
            var half = round.Frames.Count / 2;
            early += round.Frames.Take(half).Sum(frame => frame.Crowd.Values.Sum());
            late += round.Frames.Skip(half).Sum(frame => frame.Crowd.Values.Sum());
            var tickets = round.Frames.SelectMany(frame => frame.Tickets).ToList();
            sixes.Add(tickets.Count(ticket => ticket.Numbers.Count == 6));
            eights.Add(tickets.Count(ticket => ticket.Numbers.Count == 8));
            numbers += tickets.Sum(ticket => ticket.Numbers.Count);
            onHot += tickets.Sum(ticket => ticket.Numbers.Count(Hot.Contains));
        }

        Assert.InRange(Median(totals), 40_000_000, 75_000_000);
        Assert.InRange(Median(sides), 28_000_000, 50_000_000);
        Assert.True(late > early, "the money ramps up to the close");
        Assert.InRange(Median(sixes), 30, 52);
        Assert.InRange(Median(eights), 18, 34);
        // 5 of 40 balls are hot: 12.5 % at random, far more with the lean.
        Assert.True(onHot > numbers * 0.25, $"{onHot} of {numbers} numbers hot");
    }

    /// <summary>A thin room is on fewer gates with less on each and buys fewer tickets, and it still draws: at the small hours' share of the peak.</summary>
    [Fact]
    public void A_thin_room_plays_less()
    {
        long Money(double fullness) => Enumerable.Range(1, 100).Sum(roundId => Draw(roundId, [], fullness, 0).Frames.Sum(frame => frame.Crowd.Values.Sum()));
        int Tickets(double fullness) => Enumerable.Range(1, 100).Sum(roundId => Draw(roundId, [], fullness, 0).Frames.Sum(frame => frame.Tickets.Count));

        Assert.True(Money(0.28) < Money(1) * 0.5);
        Assert.True(Tickets(0.28) < Tickets(1) * 0.5);
    }

    /// <summary>
    /// The table's frames as the narrator takes them: the seven richest sit, richest first, nobody left standing outshines a seat through the betting, the
    /// totals hold the players' money and the virtual table's, the boxes count the players' tickets and the crowd's, and a round paid moves each guest's
    /// money by what its own bets won on the round's balls; in pfe the crowd never takes a seat and what it won flies under "a".
    /// </summary>
    [Fact]
    public void A_round_seats_the_richest_tells_its_bets_counts_its_tickets_and_pays_its_guests_on_its_own_balls()
    {
        var table = new Table(Uses(), Names(40));
        var round = Round(1, KenoRoundStatus.Settled);

        table.Shown.Begin(round, round.Times.Opens, Hot);
        var seats = table.Room.Seats();
        Assert.Equal(KenoRoom.SeatCount, seats.Count);
        Assert.Equal(seats.Select(seat => seat.Money).OrderByDescending(money => money), seats.Select(seat => seat.Money));

        var before = table.Room.Guests().ToDictionary(guest => guest.PlayerId, guest => guest.Money);
        var told = new List<PlacedBet>();
        var boxed = new List<PlacedTicket>();
        for (var at = round.Times.Betting; at <= round.Times.Closes; at += KenoNarrator.BettingEvery)
        {
            var frame = table.Shown.Take(round, at);
            told.AddRange(frame.Guests);
            boxed.AddRange(frame.Tickets);
            AssertNobodyStandingOutshinesASeat(table);
        }

        table.Shown.Close(round.Id);
        var players = new Dictionary<int, long> { [1] = 10_000 };
        var totals = table.Shown.Totals(players);
        var all = table.Shown.Bets(round.Id);
        Assert.Equal(told.Count, all.Guests.Count);
        Assert.Equal(boxed.Count, all.Tickets.Count);
        foreach (var gate in totals.Keys)
        {
            Assert.Equal(players.GetValueOrDefault(gate) + all.Crowd.GetValueOrDefault(gate) + all.Guests.Where(bet => bet.GateId == gate).Sum(bet => bet.Amount), totals[gate]);
        }

        PlacedTicket mine = new(1, PlayerId, 1, [1, 2, 3, 4, 5, 6], 10_000);
        var counted = table.Shown.Tickets([mine]);
        Assert.Equal(1 + all.Tickets.Count, counted.Count);
        Assert.Equal(1 + all.Tickets.Count(ticket => ticket.Numbers.Count == 6), KenoNarration.Board(counted)[0].Tickets);

        // Paid on the round's balls: each guest's money is what it came with, less its bets, plus what they returned.
        table.Shown.Paid(round);
        table.Shown.Paid(round);
        var returned = RoundRules.Settle(round.Balls!, all.Guests, []).Players.ToDictionary(player => player.PlayerId, player => player.Returned);
        foreach (var guest in table.Room.Guests())
        {
            var staked = all.Guests.Where(bet => bet.PlayerId == guest.PlayerId).Sum(bet => bet.Amount);
            Assert.Equal(Math.Min(BotSeats.MaxSeatMoney, before[guest.PlayerId] - staked + returned.GetValueOrDefault(guest.PlayerId)), guest.Money);
        }

        // pfe: the crowd never takes a seat; what it won flies under "a", only when it had money on a gate the balls win.
        var wins = KenoNarration.Wins(round, [new PlacedBet(1, PlayerId, 1, 10_000)], [mine], [.. seats.Select(seat => seat.PlayerId)], all);
        Assert.DoesNotContain(KenoNarration.CrowdBettor, wins.Seated);
        var crowdWon = all.Crowd.Keys.Intersect(Gates.Winning(round.Balls!)).Any();
        Assert.Equal(crowdWon, KenoFrames.Payouts(wins, PlayerId).Split(',').Any(entry => entry.StartsWith("a:", StringComparison.Ordinal)));
        Assert.DoesNotContain(wins.Players.Keys, id => id == KenoNarration.CrowdBettor && wins.Players[id].Tickets.Count > 0);
    }

    [Fact]
    public void A_refunded_round_gives_the_guests_their_stakes_back()
    {
        var table = new Table(Uses(), Names(40));
        var round = Round(2, KenoRoundStatus.Voided);
        table.Shown.Begin(round, round.Times.Opens, Hot);
        var before = table.Room.Guests().ToDictionary(guest => guest.PlayerId, guest => guest.Money);
        table.Shown.Take(round, round.Times.Closes);
        table.Shown.Close(round.Id);
        Assert.NotEmpty(table.Shown.Bets(round.Id).Guests);

        table.Shown.Refunded(round.Id);
        table.Shown.Refunded(round.Id);
        Assert.All(table.Room.Guests(), guest => Assert.Equal(before[guest.PlayerId], guest.Money));
    }

    [Fact]
    public void With_the_virtual_table_off_the_table_shows_its_players_alone()
    {
        var table = new Table(Uses(), Names(40), enabled: false);
        var round = Round(3, KenoRoundStatus.Settled);
        table.Shown.Begin(round, round.Times.Opens, Hot);

        Assert.Empty(table.Room.Seats());
        Assert.Equal(0, table.Room.GuestCount);
        Assert.Same(KenoShownBets.None, table.Shown.Take(round, round.Times.Closes));
        var players = new Dictionary<int, long> { [2] = 5_000 };
        Assert.Same(players, table.Shown.Totals(players));
        IReadOnlyList<PlacedTicket> tickets = [new PlacedTicket(1, PlayerId, 1, [1, 2], 10_000)];
        Assert.Same(tickets, table.Shown.Tickets(tickets));
        Assert.Equal(0, table.Crowd.Audience(round.Times.Opens));
    }

    /// <summary>Every call a line a player could have sent: its gate's name, under the client's 40 characters, whatever the gate.</summary>
    [Fact]
    public void A_guests_call_fits_the_clients_box_for_every_gate()
    {
        var random = new Random(3995);
        for (var gate = 1; gate <= 20; gate++)
        {
            for (var i = 0; i < 40; i++)
            {
                var line = KenoChatComposer.Call(gate, i % 2 == 0, random);
                Assert.InRange(line.Length, 1, KenoChatComposer.MaxLength);
                Assert.Equal(line, KenoSession.ChatLine("7:::" + line, "7"));
            }
        }

        for (var i = 0; i < 200; i++)
        {
            foreach (var line in new[] { KenoChatComposer.Won(i % 2 == 0, random), KenoChatComposer.Lost(i % 2 == 0, random), KenoChatComposer.Idle(i % 2 == 0, random) })
            {
                Assert.InRange(line.Length, 1, KenoChatComposer.MaxLength);
            }
        }
    }

    /// <summary>A call names the gate and no other: the box's own word.</summary>
    [Theory]
    [InlineData(1, "Tài")]
    [InlineData(2, "Xỉu")]
    [InlineData(14, "Thủy")]
    [InlineData(19, "Lẻ Xỉu")]
    public void A_gate_is_called_by_the_name_on_its_box(int gate, string name)
    {
        Assert.Equal(name, KenoChatComposer.NamesOf(gate)[0]);
    }

    private static void AssertNobodyStandingOutshinesASeat(Table table)
    {
        var seats = table.Room.Seats();
        var seated = seats.Select(seat => seat.PlayerId).ToHashSet();
        var poorest = seats.Min(seat => seat.Money);
        Assert.All(table.Room.Everybody().Where(entry => !seated.Contains(entry.PlayerId)), entry => Assert.True(entry.Money <= poorest, $"{entry.PlayerId} stands with {entry.Money}, a seat holds {poorest}"));
    }

    private static long Median(List<long> values) => values.Order().ElementAt(values.Count / 2);

    private static int Median(List<int> values) => values.Order().ElementAt(values.Count / 2);

    private static KenoRoundRecord Round(long id, KenoRoundStatus status) => new(
        id, id, status, RoundRules.StakeUnit,
        RoundSchedule.Approved.TimesFrom(new DateTimeOffset(2026, 11, 6, 14, 0, 0, TimeSpan.Zero).AddMinutes(id)),
        null, null, null, status == KenoRoundStatus.Voided ? null : global::Games.Keno.Draw.Of(Balls), false);

    private static CrowdUses Uses() => CrowdUses.From(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = "40",
            [$"{CrowdUses.UsesKey}:{KenoOptions.Approved.GameId}:Seats:Size"] = "16",
            [$"{CrowdUses.UsesKey}:{KenoOptions.Approved.GameId}:Seats:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{KenoOptions.Approved.GameId}:Guests:Size"] = "16",
            [$"{CrowdUses.UsesKey}:{KenoOptions.Approved.GameId}:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        })
        .Build());

    private static IReadOnlyList<KenoCrowdName> Names(int count) =>
        [.. Enumerable.Range(1, count).Select(i => new KenoCrowdName(500 + i, "name" + i.ToString(CultureInfo.InvariantCulture), DateTimeOffset.UnixEpoch))];

    private static long MoneyOf(long guestId) => KenoVirtualTable.SeatMoney(guestId);

    private static string Text(KenoVirtualRound round) =>
        string.Join('|', round.Frames.Select(frame =>
            string.Join(',', frame.Crowd.OrderBy(flight => flight.Key).Select(flight => $"{flight.Key}:{flight.Value}"))
            + ";" + string.Join(',', frame.Guests.Select(bet => $"{bet.PlayerId}:{bet.GateId}:{bet.Amount}"))
            + ";" + string.Join(',', frame.Tickets.Select(ticket => string.Join('-', ticket.Numbers) + "/" + ticket.Amount.ToString(CultureInfo.InvariantCulture)))));

    /// <summary>One host's table: its room, the crowd, the virtual table.</summary>
    private sealed class Table
    {
        public Table(CrowdUses uses, IReadOnlyList<KenoCrowdName> names, bool enabled = true)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [KenoBotOptions.EnabledKey] = enabled ? "true" : "false" })
                .Build();
            Crowd = new KenoCrowd(KenoOptions.Approved, KenoBotOptions.FromConfiguration(configuration), Calendar, uses);
            Crowd.Know(names);
            Room = new KenoRoom(new Cc30Clock(TimeProvider.System));
            Shown = new KenoVirtualTable(Crowd, Room, KenoOptions.Approved);
        }

        public KenoCrowd Crowd { get; }

        public KenoRoom Room { get; }

        public KenoVirtualTable Shown { get; }
    }
}
