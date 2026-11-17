using System.Globalization;
using Games.Xeng;
using Microsoft.Extensions.Configuration;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Xeng;
using Platform.Infrastructure.Games.Xeng;
using Platform.Protocol.Xeng;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xèng Tài Xỉu's virtual table (docs/THIET-KE-XENG.md §4.12) as the narrator drives it (<see cref="XengNarrator"/>, its calls one by one) and as it is drawn
/// (<see cref="XengVirtualPlan"/>): a round begun, its frames taken through the betting, closed at the lock, its wins worked out on the round's own result and paid
/// back to the guests. What a player socket sees of it end to end, and that nothing of it reaches the database: XengGatewayTests.
/// </summary>
public sealed class XengVirtualTableTests
{
    private const long PlayerId = 9_000_001;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static XengVirtualRound Draw(long roundId, IReadOnlyList<XengCrowdName> guests, double fullness, int seats) =>
        XengVirtualPlan.ForRound(roundId, RoundSchedule.Approved.Betting, XengNarrator.BettingFrame, guests, fullness, seats, 0, GateLimits.Approved, MoneyOf);

    [Fact]
    public void A_round_is_drawn_from_its_id_the_same_on_every_host()
    {
        var guests = Names(40);

        Assert.Equal(Text(Draw(17, guests, 1, 7)), Text(Draw(17, guests, 1, 7)));
        Assert.NotEqual(Text(Draw(17, guests, 1, 7)), Text(Draw(18, guests, 1, 7)));
    }

    /// <summary>
    /// 🔴 Every amount a whole number of thousands: it goes on the wire in hundredths of thousands, and the frames refuse anything else, so one bad amount would
    /// stop the table's frames. The crowd is on all ten gates each round; only the seated guests bet, each within its money above the richest left standing,
    /// within each gate's limit, never on both Tài and Xỉu. The frames take every amount on every result.
    /// </summary>
    [Fact]
    public void The_seated_bet_within_their_money_and_the_limits_never_both_sides_and_the_crowd_is_on_every_gate()
    {
        var guests = Names(40);
        const int Seats = 5;
        var richestFirst = guests.OrderByDescending(guest => MoneyOf(guest.PlayerId)).ThenBy(guest => guest.PlayerId).ToList();
        var floor = MoneyOf(richestFirst[Seats].PlayerId);
        var betting = 0;
        for (long roundId = 1; roundId <= 300; roundId++)
        {
            var round = Draw(roundId, guests, 1, Seats);
            Assert.Equal(XengVirtualPlan.FramesOf(RoundSchedule.Approved.Betting, XengNarrator.BettingFrame), round.Frames.Count);
            var crowd = round.Frames.SelectMany(frame => frame.Crowd).ToList();
            Assert.Equal(Gates.All.Select(gate => (int)gate), crowd.Select(flight => flight.Key).Distinct().Order());
            Assert.All(crowd, flight => Assert.True(flight.Value > 0 && flight.Value % RoundRules.StakeUnit == 0 && Gates.IsValid(flight.Key), $"{flight.Key}:{flight.Value}"));

            var bets = round.Frames.SelectMany(frame => frame.Guests).ToList();
            Assert.Equal(Enumerable.Range(1, bets.Count).Select(i => (long)i), bets.Select(bet => bet.BetId));
            Assert.All(bets, bet => Assert.True(bet.Amount > 0 && bet.Amount % RoundRules.StakeUnit == 0 && Gates.IsValid(bet.GateId), $"{bet.GateId}:{bet.Amount}"));
            Assert.All(bets, bet => Assert.Contains(bet.PlayerId, richestFirst.Take(Seats).Select(guest => guest.PlayerId)));
            foreach (var guest in bets.GroupBy(bet => bet.PlayerId))
            {
                Assert.True(MoneyOf(guest.Key) - guest.Sum(bet => bet.Amount) >= floor, "a seat never bets below the richest standing");
                Assert.False(guest.Any(bet => bet.GateId == (int)Gate.Big) && guest.Any(bet => bet.GateId == (int)Gate.Small), "a seat follows one side");
                Assert.All(guest.GroupBy(bet => bet.GateId), gate => Assert.True(gate.Sum(bet => bet.Amount) <= GateLimits.Approved.Of(gate.Key)));
            }

            betting += bets.Count > 0 ? 1 : 0;

            // The frames take every amount the table shows, on a plain stop, on LUCKY and on JACKPOT.
            var shown = new XengShownBets(bets, crowd.GroupBy(flight => flight.Key).ToDictionary(gate => gate.Key, gate => gate.Sum(flight => flight.Value)));
            foreach (var result in new[] { RoundResult.Of(9, [3]), RoundResult.Of(4, [Ring.LuckyCell, 6, 5]), RoundResult.Of(7, [Ring.JackpotCell]) })
            {
                var record = Round(roundId, result);
                var wins = XengNarration.Wins(record, [], [.. richestFirst.Take(Seats).Select(guest => guest.PlayerId)], new Dictionary<long, string>(), shown);
                Assert.NotNull(XengFrames.Finish(1, roundId, XengWire.TableId, 1, 2, XengNarration.Result(record, 1), wins, PlayerId));
            }
        }

        // §4.12: the seats bet ~90 % of rounds.
        Assert.InRange(betting, 240, 300);
    }

    /// <summary>At the peak, the crowd's money comes out around the design's ~107 M a round, its bulk on Tài and Xỉu, and later frames hold more of it: the money ramps up to the close.</summary>
    [Fact]
    public void At_the_peak_the_crowds_money_is_the_designs_and_ramps_up_to_the_close()
    {
        var totals = new List<long>();
        var sides = new List<long>();
        long early = 0;
        long late = 0;
        for (long roundId = 1; roundId <= 400; roundId++)
        {
            var round = Draw(roundId, [], 1, 0);
            var crowd = round.Frames.SelectMany(frame => frame.Crowd).ToList();
            totals.Add(crowd.Sum(flight => flight.Value));
            sides.Add(crowd.Where(flight => XengVirtualShape.FamilyOf(flight.Key) == XengGateFamily.Side).Sum(flight => flight.Value));
            var half = round.Frames.Count / 2;
            early += round.Frames.Take(half).Sum(frame => frame.Crowd.Values.Sum());
            late += round.Frames.Skip(half).Sum(frame => frame.Crowd.Values.Sum());
        }

        Assert.InRange(totals.Order().ElementAt(totals.Count / 2), 80_000_000, 140_000_000);
        Assert.InRange(sides.Order().ElementAt(sides.Count / 2), 75_000_000, 130_000_000);
        Assert.True(late > early, "the money ramps up to the close");
    }

    /// <summary>A thin room plays less, and it still draws: at the small hours' share of the peak.</summary>
    [Fact]
    public void A_thin_room_plays_less()
    {
        long Money(double fullness) => Enumerable.Range(1, 100).Sum(roundId => Draw(roundId, [], fullness, 0).Frames.Sum(frame => frame.Crowd.Values.Sum()));

        Assert.True(Money(0.28) < Money(1) * 0.5);
    }

    /// <summary>
    /// The table's frames as the narrator takes them: the seven richest sit — the player above the seat band first —, nobody left standing outshines a seat
    /// through the betting, the totals hold the player's money and the virtual table's, and a round paid moves each guest's money by what its own bets won on the
    /// round's result. In pfe the crowd is never seated and never on the JACKPOT board; what it won flies under "a".
    /// </summary>
    [Theory]
    [InlineData(9, new[] { 3 })]
    [InlineData(4, new[] { 11, 6, 5 })]
    [InlineData(7, new[] { 23 })]
    public void A_round_seats_the_richest_tells_its_bets_and_pays_its_guests_on_its_own_result(int score, int[] cells)
    {
        var table = new Table(Uses(), Names(40));
        table.Room.Join(PlayerId, "player", Balances(PlayerId, 500_000_000));
        var result = RoundResult.Of(score, cells);
        var round = Round(1, result);

        table.Shown.Begin(round, round.Times.Opens);
        var seats = table.Room.Seats();
        Assert.Equal(XengRoom.SeatCount, seats.Count);
        Assert.Equal(PlayerId, seats[0].PlayerId);
        Assert.Equal(seats.Select(seat => seat.Money).OrderByDescending(money => money), seats.Select(seat => seat.Money));

        var before = table.Room.Guests().ToDictionary(guest => guest.PlayerId, guest => guest.Money);
        var told = new List<PlacedBet>();
        for (var at = round.Times.Betting; at <= round.Times.Closes; at += XengNarrator.BettingFrame)
        {
            told.AddRange(table.Shown.Take(round, at).Guests);
            AssertNobodyStandingOutshinesASeat(table);
        }

        table.Shown.Close(round.Id);
        var players = new Dictionary<int, long> { [(int)Gate.Big] = 10_000 };
        var totals = table.Shown.Totals(players);
        var all = table.Shown.Bets(round.Id);
        Assert.Equal(told.Count, all.Guests.Count);
        foreach (var gate in totals.Keys)
        {
            Assert.Equal(players.GetValueOrDefault(gate) + all.Crowd.GetValueOrDefault(gate) + all.Guests.Where(bet => bet.GateId == gate).Sum(bet => bet.Amount), totals[gate]);
        }

        // Paid on the round's result: each guest's money is what it came with, less its bets, plus what they returned.
        table.Shown.Paid(round);
        table.Shown.Paid(round);
        var returned = RoundRules.Settle(all.Guests, result).Players.ToDictionary(player => player.PlayerId, player => player.Returned);
        foreach (var guest in table.Room.Guests())
        {
            var staked = all.Guests.Where(bet => bet.PlayerId == guest.PlayerId).Sum(bet => bet.Amount);
            Assert.Equal(Math.Min(BotSeats.MaxSeatMoney, before[guest.PlayerId] - staked + returned.GetValueOrDefault(guest.PlayerId)), guest.Money);
        }

        // pfe: the crowd never takes a seat nor a name on the JACKPOT board; what it won flies under "a", only when it had money on a gate the result pays.
        var names = table.Room.Guests().ToDictionary(guest => guest.PlayerId, guest => guest.DisplayName);
        var wins = XengNarration.Wins(round, [new PlacedBet(1, PlayerId, (int)Gate.Big, 10_000)], [.. seats.Select(seat => seat.PlayerId)], names, all);
        Assert.DoesNotContain(XengWire.CrowdBettor, wins.Seated);
        Assert.Contains(XengWire.CrowdBettor, wins.Players.Keys);
        var shown = XengNarration.Result(round, 1);
        var crowdWon = all.Crowd.Keys.Intersect(shown.WinningGates).Any();
        Assert.Equal(crowdWon, XengFrames.Payouts(shown, wins, PlayerId).Split(',').Any(entry => entry.StartsWith("a:", StringComparison.Ordinal)));
        var board = XengFrames.JackpotWinners(shown, wins);
        Assert.Equal(shown.IsJackpot, board.Length > 0);
        Assert.DoesNotContain(board.Split('|')[0].Split(',', StringSplitOptions.RemoveEmptyEntries), entry => entry.StartsWith($"{XengWire.CrowdBettor}:", StringComparison.Ordinal));
        if (shown.IsJackpot)
        {
            // JACKPOT pays every gate staked: every seated guest that bet is on the board, by its name.
            Assert.All(all.Guests.Select(bet => bet.PlayerId).Distinct(), guest => Assert.Contains($"{guest}:{names[guest]}:", board, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void A_refunded_round_gives_the_guests_their_stakes_back()
    {
        var table = new Table(Uses(), Names(40));
        var round = Round(2, RoundResult.Of(5, [7]));
        table.Shown.Begin(round, round.Times.Opens);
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
        var round = Round(3, RoundResult.Of(5, [7]));
        table.Shown.Begin(round, round.Times.Opens);

        Assert.Equal([PlayerId], table.Room.Seats().Select(seat => seat.PlayerId));
        Assert.Equal(0, table.Room.GuestCount);
        Assert.Same(XengShownBets.None, table.Shown.Take(round, round.Times.Closes));
        var players = new Dictionary<int, long> { [(int)Gate.Small] = 5_000 };
        Assert.Same(players, table.Shown.Totals(players));
        Assert.Equal(0, table.Crowd.Audience(round.Times.Opens));
    }

    /// <summary>Every guest line one a player could have sent and the client shows whole: at most 30 characters, a call naming its gate, whatever the gate.</summary>
    [Fact]
    public void A_guests_line_fits_the_clients_chat_for_every_gate()
    {
        var random = new Random(3985);
        foreach (var gate in Gates.All.Select(gate => (int)gate))
        {
            for (var i = 0; i < 40; i++)
            {
                var line = XengChatComposer.Call(gate, i % 2 == 0, random);
                Assert.InRange(line.Length, 1, XengChatComposer.MaxLength);
                Assert.Equal(line, XengSession.ChatLine("7:::" + line, "7"));
            }
        }

        for (var i = 0; i < 200; i++)
        {
            foreach (var line in new[] { XengChatComposer.Won(i % 2 == 0, random), XengChatComposer.Lost(i % 2 == 0, random), XengChatComposer.Idle(i % 2 == 0, random) })
            {
                Assert.InRange(line.Length, 1, XengChatComposer.MaxLength);
                Assert.Equal(line, XengSession.ChatLine("7:::" + line, "7"));
            }
        }
    }

    /// <summary>A call names the gate by the name on its box (as the history popup names it).</summary>
    [Theory]
    [InlineData(1, "Tài")]
    [InlineData(2, "Xỉu")]
    [InlineData(8, "BAR")]
    [InlineData(10, "777")]
    public void A_gate_is_called_by_its_name(int gate, string name)
    {
        Assert.Equal(name, XengChatComposer.NamesOf(gate)[0]);
    }

    private static void AssertNobodyStandingOutshinesASeat(Table table)
    {
        var seats = table.Room.Seats();
        var seated = seats.Select(seat => seat.PlayerId).ToHashSet();
        var poorest = seats.Min(seat => seat.Money);
        Assert.All(table.Room.Everybody().Where(entry => !seated.Contains(entry.PlayerId)), entry => Assert.True(entry.Money <= poorest, $"{entry.PlayerId} stands with {entry.Money}, a seat holds {poorest}"));
    }

    private static XengRoundRecord Round(long id, RoundResult result)
    {
        var opened = RoundSchedule.Approved.TimesFrom(new DateTimeOffset(2026, 11, 6, 14, 0, 0, TimeSpan.Zero).AddMinutes(id));
        return new(id, id, XengRoundStatus.Settled, RoundRules.StakeUnit, RoundSchedule.Approved.For(opened, result), null, null, null, result, false);
    }

    private static CrowdUses Uses() => CrowdUses.From(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = "40",
            [$"{CrowdUses.UsesKey}:{XengOptions.TaiXiu.GameId}:Seats:Size"] = "16",
            [$"{CrowdUses.UsesKey}:{XengOptions.TaiXiu.GameId}:Seats:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{XengOptions.TaiXiu.GameId}:Guests:Size"] = "16",
            [$"{CrowdUses.UsesKey}:{XengOptions.TaiXiu.GameId}:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        })
        .Build());

    private static IReadOnlyList<XengCrowdName> Names(int count) =>
        [.. Enumerable.Range(1, count).Select(i => new XengCrowdName(500 + i, "name" + i.ToString(CultureInfo.InvariantCulture), DateTimeOffset.UnixEpoch))];

    private static long MoneyOf(long guestId) => XengVirtualTable.SeatMoney(guestId);

    private static PlayerBalances Balances(long playerId, long gold) => new(playerId, gold, 1, 0, 1);

    private static string Text(XengVirtualRound round) =>
        string.Join('|', round.Frames.Select(frame =>
            string.Join(',', frame.Crowd.OrderBy(flight => flight.Key).Select(flight => $"{flight.Key}:{flight.Value}"))
            + ";" + string.Join(',', frame.Guests.Select(bet => $"{bet.PlayerId}:{bet.GateId}:{bet.Amount}"))));

    /// <summary>One host's table: its room, the crowd, the virtual table.</summary>
    private sealed class Table
    {
        public Table(CrowdUses uses, IReadOnlyList<XengCrowdName> names, bool enabled = true)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [XengBotOptions.EnabledKey] = enabled ? "true" : "false" })
                .Build();
            Crowd = new XengCrowd(XengOptions.TaiXiu, XengBotOptions.FromConfiguration(configuration), Calendar, uses);
            Crowd.Know(names);
            Room = new XengRoom(new Cc30Clock(TimeProvider.System));
            Shown = new XengVirtualTable(Crowd, Room, XengOptions.TaiXiu);
        }

        public XengCrowd Crowd { get; }

        public XengRoom Room { get; }

        public XengVirtualTable Shown { get; }
    }
}
