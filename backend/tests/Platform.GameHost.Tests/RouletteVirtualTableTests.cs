using System.Globalization;
using Games.Roulette;
using Microsoft.Extensions.Configuration;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Roulette;
using Platform.Infrastructure.Games.Roulette;
using Platform.Protocol.Roulette;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Roulette 3D's virtual table (docs/THIET-KE-ROULETTE.md §4.14) as the narrator drives it (<see cref="RouletteNarrator"/>, its calls one by one) and as it is drawn (<see cref="RouletteVirtualPlan"/>): a round begun, its
/// frames taken through the betting, closed at the lock, its wins worked out on the round's own number and paid back to the guests. What a player socket sees of it end to end, and that nothing of it reaches the database:
/// RouletteGatewayTests.
/// </summary>
public sealed class RouletteVirtualTableTests
{
    private const long PlayerId = 9_000_001;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static readonly IReadOnlyList<int> Hot = [17, 3, 20, 0, 9];

    private static RouletteVirtualRound Draw(long roundId, IReadOnlyList<RouletteCrowdName> guests, double fullness, int seats, IReadOnlyList<int>? hot = null) =>
        RouletteVirtualPlan.ForRound(roundId, RoundSchedule.Approved.Betting, RouletteNarrator.BettingFrame, guests, fullness, seats, 0, GateLimits.Approved, hot ?? Hot, MoneyOf);

    [Fact]
    public void A_round_is_drawn_from_its_id_the_same_on_every_host()
    {
        var guests = Names(40);

        Assert.Equal(Text(Draw(17, guests, 1, 7)), Text(Draw(17, guests, 1, 7)));
        Assert.NotEqual(Text(Draw(17, guests, 1, 7)), Text(Draw(18, guests, 1, 7)));
    }

    /// <summary>
    /// 🔴 Every amount a whole number of thousands: it goes on the wire in thousands, and the frames refuse anything else, so one bad amount would stop the table's frames. The crowd is on every even-money and 2:1 gate each
    /// round, on a few numbers and inside bets; only the seated guests bet, each within its money above the richest left standing, within each gate's limit, never on both sides of an even-money pair.
    /// </summary>
    [Fact]
    public void The_seated_bet_within_their_money_and_the_limits_never_both_sides_and_the_crowd_covers_what_it_should()
    {
        var guests = Names(40);
        const int Seats = 5;
        var richestFirst = guests.OrderByDescending(guest => MoneyOf(guest.PlayerId)).ThenBy(guest => guest.PlayerId).ToList();
        var floor = MoneyOf(richestFirst[Seats].PlayerId);
        var alwaysCovered = Gates.All.Select(gate => gate.Id).Where(gate => RouletteVirtualShape.FamilyOf(gate) is RouletteGateFamily.EvenMoney or RouletteGateFamily.TwoToOne).Order().ToList();
        Assert.Equal(12, alwaysCovered.Count);
        var betting = 0;
        for (long roundId = 1; roundId <= 300; roundId++)
        {
            var round = Draw(roundId, guests, 1, Seats);
            Assert.Equal(RouletteVirtualPlan.FramesOf(RoundSchedule.Approved.Betting, RouletteNarrator.BettingFrame), round.Frames.Count);
            var crowd = round.Frames.SelectMany(frame => frame.Crowd).ToList();
            var gates = crowd.Select(flight => flight.Key).Distinct().ToList();
            Assert.All(alwaysCovered, gate => Assert.Contains(gate, gates));
            Assert.InRange(gates.Count(gate => RouletteVirtualShape.FamilyOf(gate) == RouletteGateFamily.Straight), RouletteVirtualShape.FewestStraights, RouletteVirtualShape.MostStraights);
            Assert.InRange(gates.Count(gate => RouletteVirtualShape.FamilyOf(gate) == RouletteGateFamily.Inside), RouletteVirtualShape.FewestInside, RouletteVirtualShape.MostInside);
            Assert.All(crowd, flight => Assert.True(flight.Value > 0 && flight.Value % RoundRules.StakeUnit == 0 && Gates.IsValid(flight.Key), $"{flight.Key}:{flight.Value}"));

            var bets = round.Frames.SelectMany(frame => frame.Guests).ToList();
            Assert.Equal(Enumerable.Range(1, bets.Count).Select(i => (long)i), bets.Select(bet => bet.BetId));
            Assert.All(bets, bet => Assert.True(bet.Amount > 0 && bet.Amount % RoundRules.StakeUnit == 0 && Gates.IsValid(bet.GateId), $"{bet.GateId}:{bet.Amount}"));
            Assert.All(bets, bet => Assert.Contains(bet.PlayerId, richestFirst.Take(Seats).Select(guest => guest.PlayerId)));
            foreach (var guest in bets.GroupBy(bet => bet.PlayerId))
            {
                Assert.True(MoneyOf(guest.Key) - guest.Sum(bet => bet.Amount) >= floor, "a seat never bets below the richest standing");
                foreach (var (one, other) in new[] { (155, 156), (157, 158), (159, 160) })
                {
                    Assert.False(guest.Any(bet => bet.GateId == one) && guest.Any(bet => bet.GateId == other), "a seat follows one side");
                }

                Assert.All(guest.GroupBy(bet => bet.GateId), gate => Assert.True(gate.Sum(bet => bet.Amount) <= GateLimits.Approved.Of(gate.Key)));
            }

            betting += bets.Count > 0 ? 1 : 0;

            // The frames take every amount the table shows: no refused unit, on any number.
            var wins = RouletteNarration.Wins(
                new RouletteRoundRecord(roundId, roundId, RouletteRoundStatus.Settled, RoundRules.StakeUnit, RoundSchedule.Approved.TimesFrom(DateTimeOffset.UnixEpoch), null, null, null, (int)(roundId % 37), false),
                [],
                [.. richestFirst.Take(Seats).Select(guest => guest.PlayerId)],
                new RouletteShownBets(bets, crowd.GroupBy(flight => flight.Key).ToDictionary(gate => gate.Key, gate => gate.Sum(flight => flight.Value))));
            var number = (int)(roundId % 37);
            Assert.NotNull(RouletteFrames.Finish(1, roundId, RouletteWire.TableId, 1, 2, new RouletteResult(number, Gates.Winning(number)), wins, PlayerId));
        }

        Assert.InRange(betting, 250, 300);
    }

    /// <summary>At the peak, the crowd's money comes out around the design's ~100 M a round, its bulk on the even-money gates, and later frames hold more of it: the money ramps up to the close. A number the crowd plays leans hot.</summary>
    [Fact]
    public void At_the_peak_the_crowds_money_is_the_designs_and_ramps_up_to_the_close_and_leans_to_the_hot_numbers()
    {
        var totals = new List<long>();
        var evenMoney = new List<long>();
        long early = 0;
        long late = 0;
        var onHot = 0;
        var numbers = 0;
        for (long roundId = 1; roundId <= 400; roundId++)
        {
            var round = Draw(roundId, [], 1, 0);
            var crowd = round.Frames.SelectMany(frame => frame.Crowd).ToList();
            totals.Add(crowd.Sum(flight => flight.Value));
            evenMoney.Add(crowd.Where(flight => RouletteVirtualShape.FamilyOf(flight.Key) == RouletteGateFamily.EvenMoney).Sum(flight => flight.Value));
            var half = round.Frames.Count / 2;
            early += round.Frames.Take(half).Sum(frame => frame.Crowd.Values.Sum());
            late += round.Frames.Skip(half).Sum(frame => frame.Crowd.Values.Sum());
            var straights = crowd.Select(flight => flight.Key).Where(gate => RouletteVirtualShape.FamilyOf(gate) == RouletteGateFamily.Straight).Distinct().ToList();
            numbers += straights.Count;
            onHot += straights.Count(gate => Hot.Contains(gate - 1));
        }

        Assert.InRange(totals.Order().ElementAt(totals.Count / 2), 70_000_000, 130_000_000);
        Assert.InRange(evenMoney.Order().ElementAt(evenMoney.Count / 2), 40_000_000, 70_000_000);
        Assert.True(late > early, "the money ramps up to the close");
        // 5 of 37 numbers are hot: 14 % at random, more than a quarter with the lean.
        Assert.True(onHot > numbers * 0.25, $"{onHot} of {numbers} on a hot number");
    }

    /// <summary>A thin room is on fewer gates with less on each, and it still draws: at the small hours' share of the peak.</summary>
    [Fact]
    public void A_thin_room_plays_less()
    {
        long Money(double fullness) => Enumerable.Range(1, 100).Sum(roundId => Draw(roundId, [], fullness, 0).Frames.Sum(frame => frame.Crowd.Values.Sum()));

        Assert.True(Money(0.28) < Money(1) * 0.5);
    }

    /// <summary>
    /// The table's frames as the narrator takes them: the seven richest sit — the player above the seat band first —, nobody left standing outshines a seat through the betting, the totals hold the player's money and the virtual
    /// table's, and a round paid moves each guest's money by what its own bets won on the round's number.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(17)]
    public void A_round_seats_the_richest_tells_its_bets_and_pays_its_guests_on_its_own_number(int number)
    {
        var table = new Table(Uses(), Names(40));
        table.Room.Join(PlayerId, "player", Balances(PlayerId, 500_000_000));
        var round = Round(1, number);

        table.Shown.Begin(round, round.Times.Opens, Hot);
        var seats = table.Room.Seats();
        Assert.Equal(RouletteRoom.SeatCount, seats.Count);
        Assert.Equal(PlayerId, seats[0].PlayerId);
        Assert.Equal(seats.Select(seat => seat.Money).OrderByDescending(money => money), seats.Select(seat => seat.Money));

        var before = table.Room.Guests().ToDictionary(guest => guest.PlayerId, guest => guest.Money);
        var told = new List<PlacedBet>();
        for (var at = round.Times.Betting; at <= round.Times.Closes; at += RouletteNarrator.BettingFrame)
        {
            told.AddRange(table.Shown.Take(round, at).Guests);
            AssertNobodyStandingOutshinesASeat(table);
        }

        table.Shown.Close(round.Id);
        var players = new Dictionary<int, long> { [155] = 10_000 };
        var totals = table.Shown.Totals(players);
        var all = table.Shown.Bets(round.Id);
        Assert.Equal(told.Count, all.Guests.Count);
        foreach (var gate in totals.Keys)
        {
            Assert.Equal(players.GetValueOrDefault(gate) + all.Crowd.GetValueOrDefault(gate) + all.Guests.Where(bet => bet.GateId == gate).Sum(bet => bet.Amount), totals[gate]);
        }

        // Paid on the round's number: each guest's money is what it came with, less its bets, plus what they returned.
        table.Shown.Paid(round);
        table.Shown.Paid(round);
        var returned = RoundRules.Settle(all.Guests, number).Players.ToDictionary(player => player.PlayerId, player => player.Returned);
        foreach (var guest in table.Room.Guests())
        {
            var staked = all.Guests.Where(bet => bet.PlayerId == guest.PlayerId).Sum(bet => bet.Amount);
            Assert.Equal(Math.Min(BotSeats.MaxSeatMoney, before[guest.PlayerId] - staked + returned.GetValueOrDefault(guest.PlayerId)), guest.Money);
        }

        // pfe: the crowd never takes a seat; what it won flies under "a", only when it had money on a gate the number wins.
        var wins = RouletteNarration.Wins(round, [new PlacedBet(1, PlayerId, 155, 10_000)], [.. seats.Select(seat => seat.PlayerId)], all);
        Assert.DoesNotContain(RouletteNarration.CrowdBettor, wins.Seated);
        var result = RouletteNarration.Result(round);
        var crowdWon = all.Crowd.Keys.Intersect(result.WinningGates).Any();
        Assert.Equal(crowdWon, RouletteFrames.Payouts(result, wins, PlayerId).Split(',').Any(entry => entry.StartsWith("a:", StringComparison.Ordinal)));
        Assert.DoesNotContain(RouletteFrames.SeatWins(result, wins, PlayerId).Split(','), entry => entry.StartsWith("a:", StringComparison.Ordinal));
    }

    [Fact]
    public void A_refunded_round_gives_the_guests_their_stakes_back()
    {
        var table = new Table(Uses(), Names(40));
        var round = Round(2, 5);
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
        table.Room.Join(PlayerId, "player", Balances(PlayerId, 1_000_000));
        var round = Round(3, 5);
        table.Shown.Begin(round, round.Times.Opens, Hot);

        Assert.Equal([PlayerId], table.Room.Seats().Select(seat => seat.PlayerId));
        Assert.Equal(0, table.Room.GuestCount);
        Assert.Same(RouletteShownBets.None, table.Shown.Take(round, round.Times.Closes));
        var players = new Dictionary<int, long> { [156] = 5_000 };
        Assert.Same(players, table.Shown.Totals(players));
        Assert.Equal(0, table.Crowd.Audience(round.Times.Opens));
    }

    /// <summary>
    /// What a pop shares, whichever number is asked: every straight has names, the seated guests the round shows on it or a few of its guests; what it adds to the pool is every frame's money. With no guest, nobody: an ask is
    /// cancelled for that.
    /// </summary>
    [Fact]
    public void Every_number_has_names_to_share_a_pop_and_the_pool_takes_all_the_table_shows()
    {
        var round = Draw(5, Names(40), 1, 5);

        var shown = RouletteVirtualPlan.ShownToTheClose(round);

        Assert.Equal(round.Frames.Sum(frame => frame.Crowd.Values.Sum() + frame.Guests.Sum(bet => bet.Amount)), shown.VirtualStake);
        var guestIds = Names(40).Select(guest => guest.PlayerId).ToHashSet();
        for (var number = 0; number < Wheel.Pockets; number++)
        {
            var names = shown.NamesByGate[Gates.StraightOf(number)];
            Assert.NotEmpty(names);
            Assert.All(names, name => Assert.True(guestIds.Contains(name.PlayerId) && name.Amount > 0 && name.DisplayName.StartsWith("name", StringComparison.Ordinal)));
            Assert.Equal(names.Count, names.Select(name => name.PlayerId).Distinct().Count());
        }

        foreach (var bet in round.Frames.SelectMany(frame => frame.Guests).Where(bet => bet.GateId <= 37))
        {
            Assert.Contains(bet.PlayerId, shown.NamesByGate[bet.GateId].Select(name => name.PlayerId));
        }

        Assert.Equal(shown.VirtualStake, RouletteVirtualPlan.ShownToTheClose(round).VirtualStake);
        Assert.Empty(RouletteVirtualPlan.ShownToTheClose(Draw(5, [], 1, 0)).NamesByGate);
    }

    /// <summary>Every call a line a player could have sent: its gate's name, under the client's 40 characters, whatever the gate.</summary>
    [Fact]
    public void A_guests_call_fits_the_clients_box_for_every_gate()
    {
        var random = new Random(3959);
        foreach (var gate in Gates.All.Select(gate => gate.Id))
        {
            for (var i = 0; i < 40; i++)
            {
                var line = RouletteChatComposer.Call(gate, i % 2 == 0, random);
                Assert.InRange(line.Length, 1, RouletteChatComposer.MaxLength);
                Assert.Equal(line, RouletteSession.ChatLine("7:::" + line, "7"));
            }
        }

        for (var i = 0; i < 200; i++)
        {
            foreach (var line in new[] { RouletteChatComposer.Won(i % 2 == 0, random), RouletteChatComposer.Lost(i % 2 == 0, random), RouletteChatComposer.Idle(i % 2 == 0, random) })
            {
                Assert.InRange(line.Length, 1, RouletteChatComposer.MaxLength);
            }
        }
    }

    /// <summary>A call names the gate and no other.</summary>
    [Theory]
    [InlineData(155, "Đỏ")]
    [InlineData(158, "Chẵn")]
    [InlineData(18, "17")]
    [InlineData(152, "tá 1")]
    public void A_gate_is_called_by_the_name_on_its_box(int gate, string name)
    {
        Assert.Equal(name, RouletteChatComposer.NamesOf(gate)[0]);
    }

    private static void AssertNobodyStandingOutshinesASeat(Table table)
    {
        var seats = table.Room.Seats();
        var seated = seats.Select(seat => seat.PlayerId).ToHashSet();
        var poorest = seats.Min(seat => seat.Money);
        Assert.All(table.Room.Everybody().Where(entry => !seated.Contains(entry.PlayerId)), entry => Assert.True(entry.Money <= poorest, $"{entry.PlayerId} stands with {entry.Money}, a seat holds {poorest}"));
    }

    private static RouletteRoundRecord Round(long id, int number) => new(
        id, id, RouletteRoundStatus.Settled, RoundRules.StakeUnit,
        RoundSchedule.Approved.TimesFrom(new DateTimeOffset(2026, 10, 29, 14, 0, 0, TimeSpan.Zero).AddMinutes(id)),
        null, null, null, number, false);

    private static CrowdUses Uses() => CrowdUses.From(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = "40",
            [$"{CrowdUses.UsesKey}:{RouletteOptions.ThreeD.GameId}:Seats:Size"] = "16",
            [$"{CrowdUses.UsesKey}:{RouletteOptions.ThreeD.GameId}:Seats:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{RouletteOptions.ThreeD.GameId}:Guests:Size"] = "16",
            [$"{CrowdUses.UsesKey}:{RouletteOptions.ThreeD.GameId}:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        })
        .Build());

    private static IReadOnlyList<RouletteCrowdName> Names(int count) =>
        [.. Enumerable.Range(1, count).Select(i => new RouletteCrowdName(500 + i, "name" + i.ToString(CultureInfo.InvariantCulture), DateTimeOffset.UnixEpoch))];

    private static long MoneyOf(long guestId) => RouletteVirtualTable.SeatMoney(guestId);

    private static PlayerBalances Balances(long playerId, long gold) => new(playerId, gold, 1, 0, 1);

    private static string Text(RouletteVirtualRound round) =>
        string.Join('|', round.Frames.Select(frame =>
            string.Join(',', frame.Crowd.OrderBy(flight => flight.Key).Select(flight => $"{flight.Key}:{flight.Value}"))
            + ";" + string.Join(',', frame.Guests.Select(bet => $"{bet.PlayerId}:{bet.GateId}:{bet.Amount}"))));

    /// <summary>One host's table: its room, the crowd, the virtual table.</summary>
    private sealed class Table
    {
        public Table(CrowdUses uses, IReadOnlyList<RouletteCrowdName> names, bool enabled = true)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [RouletteBotOptions.EnabledKey] = enabled ? "true" : "false" })
                .Build();
            Crowd = new RouletteCrowd(RouletteOptions.ThreeD, RouletteBotOptions.FromConfiguration(configuration), Calendar, uses);
            Crowd.Know(names);
            Room = new RouletteRoom(new Cc30Clock(TimeProvider.System));
            Shown = new RouletteVirtualTable(Crowd, Room, RouletteOptions.ThreeD);
        }

        public RouletteCrowd Crowd { get; }

        public RouletteRoom Room { get; }

        public RouletteVirtualTable Shown { get; }
    }
}
