using System.Globalization;
using Games.Baccarat;
using Microsoft.Extensions.Configuration;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Baccarat;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.Infrastructure.Games.Baccarat;
using Platform.Protocol.Baccarat;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Kim Tài's virtual table (docs/THIET-KE-BACCARAT.md §4.12) as the narrator drives it (<see cref="BaccaratNarrator"/>, its calls
/// one by one) and as it is drawn (<see cref="BaccaratVirtualPlan"/>): a round begun, its frames taken through the betting,
/// closed at the lock, its wins worked out on the round's own coup and paid back to the guests. What a player socket sees of
/// it end to end, and that nothing of it reaches the database: BaccaratGatewayTests.
/// </summary>
public sealed class BaccaratVirtualTableTests
{
    private const long PlayerId = 9_000_001;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    /// <summary>A Player natural 9 over a Banker 0, no pair (codes: rank = code % 13 + 1).</summary>
    private static readonly Coup PlayerNine = new([Card(8), Card(9)], [Card(22), Card(23)]);

    /// <summary>A tie of naturals, 9 to 9, no pair.</summary>
    private static readonly Coup NineTie = new([Card(8), Card(9)], [Card(21), Card(22)]);

    [Fact]
    public void A_round_is_drawn_from_its_id_the_same_on_every_host()
    {
        var guests = Names(40);
        string Drawn(long roundId) => Text(BaccaratVirtualPlan.ForRound(
            roundId, RoundSchedule.Approved.Betting, BaccaratNarrator.BettingFrame, guests, 1, 7, BaccaratWire.SeatCount, 0, GateLimits.Approved, MoneyOf));

        Assert.Equal(Drawn(17), Drawn(17));
        Assert.NotEqual(Drawn(17), Drawn(18));
    }

    /// <summary>
    /// Every amount is a sum of the client's chips — whole thousands, so every return the rules give is whole (Banker 0.95) —;
    /// the crowd puts money on every gate each round; only the seated guests bet, each within its money above the richest left
    /// standing, within each gate's limit, and never on both sides.
    /// </summary>
    [Fact]
    public void The_seated_bet_within_their_money_and_the_limits_never_both_sides_and_the_crowd_covers_every_gate()
    {
        var guests = Names(40);
        const int Seats = 5;
        var richestFirst = guests.OrderByDescending(guest => MoneyOf(guest.PlayerId)).ThenBy(guest => guest.PlayerId).ToList();
        var floor = MoneyOf(richestFirst[Seats].PlayerId);
        var betting = 0;
        for (long roundId = 1; roundId <= 300; roundId++)
        {
            var round = BaccaratVirtualPlan.ForRound(roundId, RoundSchedule.Approved.Betting, BaccaratNarrator.BettingFrame, guests, 0.6, Seats, BaccaratWire.SeatCount, 0, GateLimits.Approved, MoneyOf);
            Assert.Equal(BaccaratVirtualPlan.FramesOf(RoundSchedule.Approved.Betting, BaccaratNarrator.BettingFrame), round.Frames.Count);
            var crowd = round.Frames.SelectMany(frame => frame.Crowd).ToList();
            Assert.Equal([1, 2, 3, 4, 5], crowd.Select(flight => flight.Key).Distinct().Order());
            Assert.All(crowd, flight => Assert.True(flight.Value > 0 && flight.Value % RoundRules.StakeUnit == 0, $"{flight.Value}"));

            var bets = round.Frames.SelectMany(frame => frame.Guests).ToList();
            Assert.Equal(Enumerable.Range(1, bets.Count).Select(i => (long)i), bets.Select(bet => bet.BetId));
            Assert.All(bets, bet => Assert.True(bet.Amount > 0 && bet.Amount % RoundRules.StakeUnit == 0, $"{bet.Amount}"));
            Assert.All(bets, bet => Assert.Contains(bet.PlayerId, richestFirst.Take(Seats).Select(guest => guest.PlayerId)));
            foreach (var guest in bets.GroupBy(bet => bet.PlayerId))
            {
                Assert.True(MoneyOf(guest.Key) - guest.Sum(bet => bet.Amount) >= floor, "a seat never bets below the richest standing");
                Assert.False(guest.Any(bet => bet.GateId == (int)Gate.Player) && guest.Any(bet => bet.GateId == (int)Gate.Banker), "a seat follows one side");
                Assert.All(guest.GroupBy(bet => bet.GateId), gate => Assert.True(gate.Sum(bet => bet.Amount) <= GateLimits.Approved.Of(gate.Key)));
            }

            betting += bets.Count > 0 ? 1 : 0;
            // The rules settle every bet the table shows: whole returns, no remainder refused.
            RoundRules.Settle([.. bets, .. crowd.Select((flight, i) => new PlacedBet(10_000 + i, 0, flight.Key, flight.Value))], PlayerNine, Paytable.KimTai);
        }

        Assert.InRange(betting, 250, 300);
    }

    /// <summary>
    /// At the peak, the crowd's money on each gate comes out around its median (<see cref="BaccaratVirtualShape.GateMedians"/>),
    /// Player and Banker the bulk, and later frames hold more of it: the money ramps up to the close.
    /// </summary>
    [Fact]
    public void At_the_peak_the_crowds_money_is_each_gates_median_and_ramps_up_to_the_close()
    {
        var totals = new List<long>[5];
        for (var gate = 0; gate < 5; gate++)
        {
            totals[gate] = [];
        }

        long early = 0;
        long late = 0;
        for (long roundId = 1; roundId <= 400; roundId++)
        {
            var round = BaccaratVirtualPlan.ForRound(roundId, RoundSchedule.Approved.Betting, BaccaratNarrator.BettingFrame, [], 1, 0, BaccaratWire.SeatCount, 0, GateLimits.Approved, MoneyOf);
            for (var gate = 1; gate <= 5; gate++)
            {
                totals[gate - 1].Add(round.Frames.Sum(frame => frame.Crowd.GetValueOrDefault(gate)));
            }

            var half = round.Frames.Count / 2;
            early += round.Frames.Take(half).Sum(frame => frame.Crowd.Values.Sum());
            late += round.Frames.Skip(half).Sum(frame => frame.Crowd.Values.Sum());
        }

        for (var gate = 0; gate < 5; gate++)
        {
            var median = totals[gate].Order().ElementAt(totals[gate].Count / 2);
            Assert.InRange(median, BaccaratVirtualShape.GateMedians[gate] * 0.75, BaccaratVirtualShape.GateMedians[gate] * 1.25);
        }

        Assert.True(late > early, "the money ramps up to the close");
    }

    /// <summary>
    /// The table's frames as the narrator takes them: the seven richest sit — the player above the seat band first —, nobody
    /// left standing outshines a seat through the betting, the totals hold the player's money and the virtual table's, and a
    /// round paid moves each guest's money by what its own bets won on the round's coup (the tie gives its sides back).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_round_seats_the_richest_tells_its_bets_and_pays_its_guests_on_its_own_coup(bool tie)
    {
        var table = new Table(Uses(), Names(40));
        table.Room.Join(PlayerId, "player", Balances(PlayerId, 500_000_000));
        var round = Round(1, tie ? NineTie : PlayerNine);

        table.Shown.Begin(round, round.Times.Opens);
        var seats = table.Room.Seats();
        Assert.Equal(BaccaratWire.SeatCount, seats.Count);
        Assert.Equal(PlayerId, seats[0].PlayerId);
        Assert.Equal(seats.Select(seat => seat.Money).OrderByDescending(money => money), seats.Select(seat => seat.Money));

        var before = table.Room.Guests().ToDictionary(guest => guest.PlayerId, guest => guest.Money);
        var told = new List<PlacedBet>();
        var crowd = new Dictionary<int, long>();
        for (var at = round.Times.Betting; at <= round.Times.Closes; at += BaccaratNarrator.BettingFrame)
        {
            var shown = table.Shown.Take(round, at);
            told.AddRange(shown.Guests);
            foreach (var (gate, amount) in shown.Crowd)
            {
                crowd[gate] = crowd.GetValueOrDefault(gate) + amount;
            }

            AssertNobodyStandingOutshinesASeat(table);
        }

        table.Shown.Close(round.Id);
        var players = new Dictionary<int, long> { [1] = 10_000 };
        var totals = table.Shown.Totals(players);
        var all = table.Shown.Bets(round.Id);
        Assert.Equal(told.Count, all.Guests.Count);
        for (var gate = 1; gate <= 5; gate++)
        {
            Assert.Equal(players.GetValueOrDefault(gate) + all.Crowd.GetValueOrDefault(gate) + all.Guests.Where(bet => bet.GateId == gate).Sum(bet => bet.Amount), totals[gate]);
        }

        // Paid on the round's coup: each guest's money is what it came with, less its bets, plus what they returned.
        table.Shown.Paid(round);
        table.Shown.Paid(round);
        var returned = RoundRules.Settle(all.Guests, round.Coup, Paytable.KimTai).Players.ToDictionary(player => player.PlayerId, player => player.Returned);
        foreach (var guest in table.Room.Guests())
        {
            var staked = all.Guests.Where(bet => bet.PlayerId == guest.PlayerId).Sum(bet => bet.Amount);
            Assert.Equal(Math.Min(BotSeats.MaxSeatMoney, before[guest.PlayerId] - staked + returned.GetValueOrDefault(guest.PlayerId)), guest.Money);
        }

        // pfe: the crowd's returns under "a", every gate the coup paid back to it — on a tie its sides given back.
        var wins = BaccaratNarration.Wins(round, [new PlacedBet(1, PlayerId, 1, 10_000)], [.. seats.Select(seat => seat.PlayerId)], Paytable.KimTai, all);
        var reveal = BaccaratNarration.Reveal(round);
        var pwr = BaccaratFrames.PlayerWins(reveal, wins, PlayerId).Split(',');
        Assert.Contains(pwr, entry => entry.StartsWith("a:", StringComparison.Ordinal) && (!tie || entry.Split(':').Length == 3));
        Assert.Contains(BaccaratFrames.Payouts(reveal, wins, PlayerId).Split(','), entry => entry.StartsWith("a:", StringComparison.Ordinal));
        Assert.DoesNotContain(BaccaratNarration.CrowdBettor, wins.Seated);
    }

    [Fact]
    public void A_refunded_round_gives_the_guests_their_stakes_back()
    {
        var table = new Table(Uses(), Names(40));
        var round = Round(2, PlayerNine);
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
        var round = Round(3, PlayerNine);
        table.Shown.Begin(round, round.Times.Opens);

        Assert.Equal([PlayerId], table.Room.Seats().Select(seat => seat.PlayerId));
        Assert.Equal(0, table.Room.GuestCount);
        Assert.Same(BaccaratShownBets.None, table.Shown.Take(round, round.Times.Closes));
        var players = new Dictionary<int, long> { [2] = 5_000 };
        Assert.Same(players, table.Shown.Totals(players));
        Assert.Equal(0, table.Crowd.Audience(round.Times.Opens));
    }

    private static void AssertNobodyStandingOutshinesASeat(Table table)
    {
        var seats = table.Room.Seats();
        var seated = seats.Select(seat => seat.PlayerId).ToHashSet();
        var poorest = seats.Min(seat => seat.Money);
        Assert.All(table.Room.Everybody().Where(entry => !seated.Contains(entry.PlayerId)), entry => Assert.True(entry.Money <= poorest, $"{entry.PlayerId} stands with {entry.Money}, a seat holds {poorest}"));
    }

    private static BaccaratRoundRecord Round(long id, Coup coup) => new(
        id, id, BaccaratRoundStatus.Settled, RoundRules.StakeUnit,
        RoundSchedule.Approved.TimesFrom(new DateTimeOffset(2026, 10, 29, 14, 0, 0, TimeSpan.Zero).AddMinutes(id), coup.Player.Count + coup.Banker.Count),
        null, null, null, coup, new string('a', Commitment.KeyLength), 0, new string('0', 32), false);

    private static CrowdUses Uses() => CrowdUses.From(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = "40",
            [$"{CrowdUses.UsesKey}:{BaccaratOptions.KimTai.GameId}:Seats:Size"] = "16",
            [$"{CrowdUses.UsesKey}:{BaccaratOptions.KimTai.GameId}:Seats:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{BaccaratOptions.KimTai.GameId}:Guests:Size"] = "16",
            [$"{CrowdUses.UsesKey}:{BaccaratOptions.KimTai.GameId}:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        })
        .Build());

    private static IReadOnlyList<BaccaratCrowdName> Names(int count) =>
        [.. Enumerable.Range(1, count).Select(i => new BaccaratCrowdName(500 + i, "name" + i.ToString(CultureInfo.InvariantCulture), DateTimeOffset.UnixEpoch))];

    private static long MoneyOf(long guestId) => BaccaratVirtualTable.SeatMoney(guestId);

    private static PlayerBalances Balances(long playerId, long gold) => new(playerId, gold, 1, 0, 1);

    private static Card Card(int code) => new(code);

    private static string Text(BaccaratVirtualRound round) =>
        string.Join('|', round.Frames.Select(frame =>
            string.Join(',', frame.Crowd.OrderBy(flight => flight.Key).Select(flight => $"{flight.Key}:{flight.Value}"))
            + ";" + string.Join(',', frame.Guests.Select(bet => $"{bet.PlayerId}:{bet.GateId}:{bet.Amount}"))));

    /// <summary>One host's table: its room, the crowd, the virtual table.</summary>
    private sealed class Table
    {
        public Table(CrowdUses uses, IReadOnlyList<BaccaratCrowdName> names, bool enabled = true)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [BaccaratBotOptions.EnabledKey] = enabled ? "true" : "false" })
                .Build();
            Crowd = new BaccaratCrowd(BaccaratOptions.KimTai, BaccaratBotOptions.FromConfiguration(configuration), Calendar, uses);
            Crowd.Know(names);
            Room = new BaccaratRoom(new Cc30Clock(TimeProvider.System));
            Shown = new BaccaratVirtualTable(Crowd, Room, BaccaratOptions.KimTai);
        }

        public BaccaratCrowd Crowd { get; }

        public BaccaratRoom Room { get; }

        public BaccaratVirtualTable Shown { get; }
    }
}
