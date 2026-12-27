using Games.Sicbo;
using Microsoft.Extensions.Configuration;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Sicbo;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Protocol.Sicbo;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// The virtual table told as the narrator tells it (<see cref="SicboNarrator"/>, its calls one by one): a round begun, its
/// frames taken every 500 ms of betting with the players' bets and merged into <c>tbr</c> (<c>lbd</c>, <c>tbd</c>,
/// <c>psm</c>), closed at the lock, its wins worked out on the round's own dice for <c>pfe</c> and paid back to the guests.
/// What a player socket sees of it end to end, and that nothing of it reaches the database: SicboGatewayTests.
/// </summary>
public sealed class SicboVirtualTableTests
{
    private const long PlayerId = 9_000_001;

    /// <summary>A player above the seat band's top (BotSeats.MaxSeatMoney): richer than any guest, it always sits, first.</summary>
    private const long Rich = 500_000_000;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    /// <summary>22:00 in Vietnam: the table near its fullest.</summary>
    private static readonly DateTimeOffset Evening = new(2026, 10, 12, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_tables_bets_tell_the_players_and_the_virtual_tables_together()
    {
        var table = new Table();
        var round = Round(1, new Dice(6, 6, 5), new RoundBonus(10, 10));
        table.Room.Join(PlayerId, "player1", new PlayerBalances(PlayerId, Rich, 1, 0, 1));
        table.Shown.Begin(round, round.Times.Betting);

        // The seven richest sit: the player — above the seat band's top — first, the richest guests after it; no guest left
        // standing holds more than a seated one.
        var seats = table.Room.Seats();
        Assert.Equal(SicboWire.SeatCount, seats.Count);
        Assert.Equal(PlayerId, seats[0].PlayerId);
        Assert.All(seats.Skip(1), seat => Assert.InRange(seat.Money, SicboVirtualTable.LeastMoney, BotSeats.MaxSeatMoney));
        var guestIds = seats.Skip(1).Select(seat => seat.PlayerId).ToHashSet();
        Assert.All(table.Room.Guests().Where(guest => !guestIds.Contains(guest.PlayerId)), guest => Assert.True(guest.Money <= seats.Skip(1).Min(seat => seat.Money)));
        var startMoney = seats.Skip(1).ToDictionary(seat => seat.PlayerId, seat => seat.Money);

        // Every tbr of the betting time, the player betting 10K on Tài in the first: as the narrator merges them.
        PlacedBet[] playersBets = [new(1, PlayerId, 3, 10_000)];
        var players = new Dictionary<int, long> { [3] = 10_000 };
        var told = new Dictionary<int, long>(players);
        var staked = new Dictionary<long, long>();
        var flights = 0;
        var seatedFlights = 0;
        for (var at = SicboNarrator.BettingFrame; at < round.Times.Closes - round.Times.Betting; at += SicboNarrator.BettingFrame)
        {
            var shown = table.Shown.Take(round, round.Times.Betting + at);
            var seated = table.Room.Seats();
            var newBets = SicboNarration.NewBets([.. at == SicboNarrator.BettingFrame ? playersBets : [], .. shown.Guests], [.. seated.Select(seat => seat.PlayerId)], shown.Crowd);
            var tbr = SicboFrames.TableBetting(SicboWire.TableId, 1, round.Gn, table.Shown.Totals(players), newBets, seated);

            foreach (var entry in tbr["lbd"]!.AsArray().Select(item => item!.AsObject().Single()))
            {
                // "a" — the crowd and anybody not seated — is 0 here.
                var bettor = entry.Key == "a" ? 0 : Whole(entry.Key);
                Assert.True(bettor == 0 || bettor == PlayerId || guestIds.Contains(bettor), $"lbd names {entry.Key}");
                foreach (var (gate, amount) in GateAmounts(entry.Value!.GetValue<string>()))
                {
                    if (bettor != PlayerId)
                    {
                        told[gate] = told.GetValueOrDefault(gate) + amount;
                    }

                    flights++;
                    seatedFlights += bettor != 0 && bettor != PlayerId ? 1 : 0;
                    staked[bettor] = staked.GetValueOrDefault(bettor) + amount;
                }
            }

            // tbd is what every lbd told up to now, the player's money with it; psm the seats' money now.
            Assert.Equal(SicboFrames.GateAmounts(told), tbr["tbd"]!.GetValue<string>());
            Assert.Equal(
                string.Join(',', seated.Select(seat => $"{seat.PlayerId}:{SicboFrames.Hundredths(seat.PlayerId == PlayerId ? Rich : startMoney[seat.PlayerId] - staked.GetValueOrDefault(seat.PlayerId))}")),
                tbr["psm"]!.GetValue<string>());
        }

        Assert.Equal(10_000, staked[PlayerId]);
        Assert.True(flights > 1_000, $"{flights} flights");
        Assert.True(seatedFlights > 5, $"{seatedFlights} flights from the seats");
        Assert.Equal(52, told.Count);

        // The lock counts what no tbr told any more: the frame a tbr would have told at the close.
        table.Shown.Close(round.Id);
        var all = table.Shown.Bets(round.Id);
        Assert.Equal(
            SicboFrames.GateAmounts(Add(players, all)),
            SicboFrames.GateAmounts(table.Shown.Totals(players)));
    }

    [Fact]
    public void A_finished_round_tells_the_virtual_tables_wins_on_the_rounds_own_dice_and_pays_its_guests()
    {
        var table = new Table();
        // 6-6-5: Tài, Lẻ, Đôi 6, Cặp 5-6, 1 mặt 5 and 6, Tổng 17 win — the bonus ×10 on Đôi 6.
        var round = Round(2, new Dice(6, 6, 5), new RoundBonus(10, 10));
        table.Room.Join(PlayerId, "player1", new PlayerBalances(PlayerId, Rich, 1, 0, 1));
        table.Shown.Begin(round, round.Times.Betting);
        table.Shown.Close(round.Id);
        PlacedBet[] playersBets = [new(1, PlayerId, 3, 10_000), new(2, PlayerId, 10, 2_000), new(3, PlayerId, 4, 5_000)];
        var seats = table.Room.Seats().Select(seat => seat.PlayerId).ToList();
        var before = table.Room.Seats().ToDictionary(seat => seat.PlayerId, seat => seat.Money);
        var shown = table.Shown.Bets(round.Id);

        var wins = SicboNarration.Wins(round, playersBets, seats, shown);
        var pfe = SicboFrames.Finish(7, round.Gn, SicboWire.TableId, 4, 1_000, 2_000, wins, PlayerId);

        // Every winning gate's net over the table: all its money — the player's and the virtual table's — × (rate × bonus − 1).
        var money = Add(Gates.Of(3).Id, 10_000, Add(10, 2_000, Add(4, 5_000, Add(new Dictionary<int, long>(), shown))));
        var winning = Gates.Winning(round.Draw.Dice);
        Assert.Equal(
            string.Join(',', winning.Where(money.ContainsKey).Select(gate => $"{gate}:{SicboFrames.Hundredths(money[gate] * ((Times(round, gate)) - 1))}")),
            pfe["tbr"]!.GetValue<string>());

        // What flies back is all of each winning gate's money × rate × bonus: the seats', the others' ("a"), the player's own.
        var flown = new Dictionary<int, long>();
        foreach (var part in pfe["prd"]!.GetValue<string>().Split(',').Where(part => part.Contains('|', StringComparison.Ordinal)))
        {
            var who = part[..part.IndexOf(':', StringComparison.Ordinal)];
            Assert.True(who == "a" || seats.Contains(Whole(who)), $"prd names {who}");
            foreach (var gate in part[(who.Length + 1)..].Split(';'))
            {
                var id = (int)Whole(gate.Split('|')[0]);
                flown[id] = flown.GetValueOrDefault(id) + Coins(gate.Split('|')[1]);
            }
        }

        Assert.Equal(winning.Where(money.ContainsKey).ToDictionary(gate => gate, gate => money[gate] * Times(round, gate)), flown);

        // The player's own is its own alone: 10K on Tài × 2, 2K on Đôi 6 × 11 × 10.
        Assert.Equal(20_000 + 220_000, pfe["wam"]!.GetValue<long>());
        Assert.Equal("3:100:w,10:2180:w", pfe["brs"]!.GetValue<string>());

        // The guests are paid what they won, each from the money its bets left it; the player's money is the bus's alone.
        table.Shown.Paid(round);
        table.Shown.Paid(round);
        var staked = shown.Guests.GroupBy(bet => bet.PlayerId).ToDictionary(guest => guest.Key, guest => guest.Sum(bet => bet.Amount));
        foreach (var seat in table.Room.Seats().Where(seat => seat.PlayerId != PlayerId))
        {
            var returned = wins.Players.TryGetValue(seat.PlayerId, out var played) ? played.Returned : 0;
            Assert.Equal(Math.Min(BotSeats.MaxSeatMoney, before[seat.PlayerId] + returned), seat.Money);
            Assert.True(staked.ContainsKey(seat.PlayerId) || returned == 0);
        }

        Assert.Equal(Rich, table.Room.Seats()[0].Money);
    }

    [Fact]
    public void A_guests_money_moves_with_its_own_bets_and_wins_only_and_stays_between_the_least_a_guest_holds_and_the_seat_bands_top()
    {
        var table = new Table();
        var random = new Random(5);
        var seen = new HashSet<long>();
        for (long id = 1; id <= 60; id++)
        {
            var dice = new Dice(1 + random.Next(6), 1 + random.Next(6), 1 + random.Next(6));
            var round = Round(id, dice, null);
            table.Shown.Begin(round, round.Times.Betting);
            var before = table.Room.Guests().ToDictionary(guest => guest.PlayerId, guest => guest.Money);
            foreach (var guest in table.Room.Guests())
            {
                if (seen.Add(guest.PlayerId))
                {
                    // First seated by this host: its money drawn from its id.
                    Assert.Equal(SicboVirtualTable.InitialMoney(guest.PlayerId), guest.Money);
                }
            }

            // A guest is a real bot whose real wallet moves elsewhere: the bus never reaches its seat.
            Assert.All(before.Keys, guest => Assert.False(table.Room.Offer(new PlayerBalances(guest, 5_000_000_000, 99, 0, 1))));
            table.Shown.Take(round, round.Times.Closes);
            table.Shown.Close(round.Id);
            var bets = table.Shown.Bets(round.Id).Guests;
            var wins = SicboNarration.Wins(round, [], [], table.Shown.Bets(round.Id));
            table.Shown.Paid(round);

            foreach (var guest in table.Room.Guests())
            {
                var staked = bets.Where(bet => bet.PlayerId == guest.PlayerId).Sum(bet => bet.Amount);
                var returned = wins.Players.TryGetValue(guest.PlayerId, out var played) ? played.Returned : 0;
                Assert.Equal(Math.Min(BotSeats.MaxSeatMoney, before[guest.PlayerId] - staked + returned), guest.Money);
                Assert.InRange(guest.Money, SicboVirtualTable.LeastMoney, BotSeats.MaxSeatMoney);
                Assert.Equal(0, guest.Money % 1_000);
            }
        }
    }

    /// <summary>
    /// The owner's web tests: "người chơi cùng bàn lại nhiều tiền hơn người ngồi ghế" (2026-10-13) — the players list showed
    /// guests richer than the seated bots, who sat in the order they came, all with 20 to 200 million; and "người với bot như
    /// nhau, ai nhiều tiền thì được ngồi ghế" (2026-10-14) — a player with little money sat over richer bots. Now the seven
    /// richest sit, a player or a guest alike, the money is spread as a real table's, and only a seated guest bets, never
    /// below the richest left standing: through the betting and after the payout — with no player, a poor one standing, a rich
    /// one seated — nobody standing outshines a seat, at the evening peak, a roster of 200 bots as on production, the money
    /// moving round after round.
    /// </summary>
    [Fact]
    public void The_seven_richest_sit_and_nobody_left_standing_outshines_a_seat_through_the_round()
    {
        foreach (var player in new long?[] { null, 1_000_000, Rich })
        {
            var table = new Table(bots: 200);
            if (player is { } gold)
            {
                table.Room.Join(PlayerId, "player1", new PlayerBalances(PlayerId, gold, 1, 0, 1));
            }

            // The poor player stands: seven guests sit; the rich one sits first: six.
            var players = player == Rich ? 1 : 0;

            var random = new Random(9);
            var seated = new List<long>();
            var standing = new List<long>();
            var changed = 0;
            HashSet<long> previous = [];
            const int Rounds = 300;
            for (long id = 1; id <= Rounds; id++)
            {
                var round = new SicboRoundRecord(
                    id, id, SicboRoundStatus.Settled, 1_000, RoundSchedule.Measured.TimesFrom(Evening, false), null, null, null,
                    new RoundDraw(new Dice(1 + random.Next(6), 1 + random.Next(6), 1 + random.Next(6)), null, new string('b', Commitment.KeyRLength), new string('a', Commitment.KeyLength)), Md5: string.Empty, Steered: false);
                table.Shown.Begin(round, round.Times.Betting);
                var seats = table.Room.Seats().Where(seat => seat.PlayerId != PlayerId).Select(seat => seat.PlayerId).ToHashSet();
                Assert.Equal(SicboWire.SeatCount - players, seats.Count);
                Assert.Equal(players == 1, table.Room.Seats().Any(seat => seat.PlayerId == PlayerId));
                AssertNobodyStandingOutshinesASeat(table, seats, players == 0 ? player : null);
                seated.AddRange(table.Room.Guests().Where(guest => seats.Contains(guest.PlayerId)).Select(guest => guest.Money));
                standing.AddRange(table.Room.Guests().Where(guest => !seats.Contains(guest.PlayerId)).Select(guest => guest.Money));
                changed += id > 1 ? seats.Count(seat => !previous.Contains(seat)) : 0;
                previous = seats;

                table.Shown.Take(round, round.Times.Closes);
                table.Shown.Close(round.Id);
                Assert.All(table.Shown.Bets(round.Id).Guests, bet => Assert.Contains(bet.PlayerId, seats));
                AssertNobodyStandingOutshinesASeat(table, seats, players == 0 ? player : null);
                table.Shown.Paid(round);
                AssertNobodyStandingOutshinesASeat(table, seats, players == 0 ? player : null);
            }

            // Seated: tens of millions to 200 million; standing: a few million, low tens of millions at the most.
            seated.Sort();
            standing.Sort();
            Assert.InRange(seated[seated.Count / 10], 15_000_000, 60_000_000);
            Assert.InRange(seated[seated.Count / 2], 25_000_000, 100_000_000);
            Assert.InRange(standing[standing.Count / 2], 2_000_000, 8_000_000);
            Assert.InRange(standing[standing.Count * 9 / 10], 8_000_000, 35_000_000);
            // About one seat in six changes a round: one of the seven, or of the six a player leaves (at 20 rounds and in the
            // order the guests came: 96 % of the seats as they were).
            Assert.InRange(1 - ((double)changed / (Rounds - 1) / (SicboWire.SeatCount - players)), 0.78, 0.9);
        }

        // The standing player's money, when one stands, counts as a standing guest's.
        static void AssertNobodyStandingOutshinesASeat(Table table, HashSet<long> seats, long? standingPlayer)
        {
            var guests = table.Room.Guests();
            var poorestSeat = guests.Where(guest => seats.Contains(guest.PlayerId)).Min(guest => guest.Money);
            var richestStanding = Math.Max(guests.Where(guest => !seats.Contains(guest.PlayerId)).Max(guest => guest.Money), standingPlayer ?? 0);
            Assert.True(richestStanding <= poorestSeat, $"standing {richestStanding} over a seat's {poorestSeat}");
        }
    }

    /// <summary>
    /// The crowd's names split as on production (deploy/compose.yml: 15,000 names; Sicbo's 13 seat names for 5.5 minutes of their
    /// stint, 90 guests for 5 — docs/THIET-KE-BOT-CHUNG.md §3.1, seat source (b); owner, 2026-10-16: wallet bots for card games
    /// only). At the evening peak and in the small hours: the candidates come with the seat band's money and sit, the standing
    /// hold less, nobody standing outshines a seat through the round, and the seats change about as Sunwin's do — 1.76 a round
    /// in the 11/10 capture; measured here 1.79 at 21:00 and 1.78 at 04:00 (2 × 7 × a minute ÷ 5.5 minutes counts a seat
    /// left and a seat taken in the same round twice).
    /// </summary>
    [Fact]
    public void With_productions_names_the_candidates_sit_in_the_seat_band_and_the_seats_change_as_on_sunwin()
    {
        var uses = CrowdUses.From(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [CrowdUses.ReserveKey] = "15000",
                [$"{CrowdUses.UsesKey}:{SicboVariants.TaiPhuGameId}:Seats:Size"] = "13",
                [$"{CrowdUses.UsesKey}:{SicboVariants.TaiPhuGameId}:Seats:StayMinutes"] = "5.5",
                [$"{CrowdUses.UsesKey}:{SicboVariants.TaiPhuGameId}:Guests:Size"] = "90",
                [$"{CrowdUses.UsesKey}:{SicboVariants.TaiPhuGameId}:Guests:StayMinutes"] = "5",
            })
            .Build());
        IReadOnlyList<SicboCrowdName> names =
            [.. Enumerable.Range(0, 15_000).Select(i => new SicboCrowdName(100_000 + i, "name" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), DateTimeOffset.UnixEpoch))];

        // 21:00 and 04:00 in Vietnam: the audience's fullest hour and its thinnest.
        foreach (var start in new[] { new DateTimeOffset(2026, 10, 12, 14, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 10, 12, 21, 0, 0, TimeSpan.Zero) })
        {
            var table = new Table(uses, names);
            var random = new Random(11);
            var seated = new List<long>();
            var standing = new List<long>();
            var standingCount = 0;
            var fullnessSum = 0.0;
            var shortRounds = 0;
            var changed = 0;
            HashSet<long> previous = [];
            const int Rounds = 300;
            for (long id = 1; id <= Rounds; id++)
            {
                var round = new SicboRoundRecord(
                    id, id, SicboRoundStatus.Settled, 1_000, RoundSchedule.Measured.TimesFrom(start.AddMinutes(id), false), null, null, null,
                    new RoundDraw(new Dice(1 + random.Next(6), 1 + random.Next(6), 1 + random.Next(6)), null, new string('b', Commitment.KeyRLength), new string('a', Commitment.KeyLength)), Md5: string.Empty, Steered: false);
                table.Shown.Begin(round, round.Times.Betting);
                var present = table.Crowd.GuestsAt(round.Id, round.Times.Opens, 1);
                shortRounds += present.Candidates.Count < SicboWire.SeatCount ? 1 : 0;
                standingCount += present.Standing.Count;
                fullnessSum += BotAudience.Fullness(SicboVariants.TaiPhuGameId, round.Times.Opens, Calendar.TimeZone);
                var seats = table.Room.Seats().Select(seat => seat.PlayerId).ToHashSet();
                Assert.Equal(SicboWire.SeatCount, seats.Count);
                Assert.Subset(present.All.Select(guest => guest.PlayerId).ToHashSet(), seats);
                AssertNobodyStandingOutshinesASeat(table, seats);
                seated.AddRange(table.Room.Guests().Where(guest => seats.Contains(guest.PlayerId)).Select(guest => guest.Money));
                // The standing guests' money — not the spare candidates', who stand with the seat band's.
                var guestIds = present.Standing.Select(guest => guest.PlayerId).ToHashSet();
                standing.AddRange(table.Room.Guests().Where(guest => guestIds.Contains(guest.PlayerId) && !seats.Contains(guest.PlayerId)).Select(guest => guest.Money));
                changed += id > 1 ? seats.Count(seat => !previous.Contains(seat)) : 0;
                previous = seats;

                table.Shown.Take(round, round.Times.Closes);
                table.Shown.Close(round.Id);
                AssertNobodyStandingOutshinesASeat(table, seats);
                table.Shown.Paid(round);
                AssertNobodyStandingOutshinesASeat(table, seats);
            }


            // About 1.76 seats change a round; the candidates fall short of the seven seats in a few rounds of a hundred (1.3 %
            // measured); as many standing as the room is full.
            Assert.InRange((double)changed / (Rounds - 1), 1.5, 2.1);
            Assert.InRange(shortRounds, 0, Rounds * 4 / 100);
            Assert.InRange((double)standingCount / Rounds, 90 * fullnessSum / Rounds * 0.8, 90 * fullnessSum / Rounds * 1.2);
            // The seats in the seat band (measured: the middle one ~113 million, one in ten under ~51), the standing below it:
            // a few million, under the band's floor nearly always.
            seated.Sort();
            standing.Sort();
            Assert.InRange(seated[seated.Count / 10], 30_000_000, 80_000_000);
            Assert.InRange(seated[seated.Count / 2], 80_000_000, 150_000_000);
            Assert.True(standing[standing.Count * 99 / 100] < BotSeats.MinSeatMoney, $"standing p99 {standing[standing.Count * 99 / 100]}");
            Assert.InRange(standing[standing.Count / 2], 2_000_000, 8_000_000);
        }

        static void AssertNobodyStandingOutshinesASeat(Table table, HashSet<long> seats)
        {
            var guests = table.Room.Guests();
            var poorestSeat = guests.Where(guest => seats.Contains(guest.PlayerId)).Min(guest => guest.Money);
            var richestStanding = guests.Where(guest => !seats.Contains(guest.PlayerId)).Select(guest => guest.Money).DefaultIfEmpty(0).Max();
            Assert.True(richestStanding <= poorestSeat, $"standing {richestStanding} over a seat's {poorestSeat}");
        }
    }

    /// <summary>
    /// A guest comes to the table with its money drawn from its id, spread as a real table's: a few million in the middle, one
    /// in ten above ~25 million, one in a hundred near 100 million; whole thousands, between the least a guest holds and 200
    /// million. It keeps what its bets and wins make of it while it stays, and comes back with its own again — kept from one
    /// stay to the next, the house's edge took the seated to the floor within a day.
    /// </summary>
    [Fact]
    public void A_guest_comes_with_its_own_money_spread_as_a_real_tables_and_keeps_it_while_it_stays()
    {
        List<long> money = [.. Enumerable.Range(1, 100_000).Select(id => SicboVirtualTable.InitialMoney(id)).Order()];
        Assert.All(money, amount => Assert.True(amount % 1_000 == 0 && amount is >= SicboVirtualTable.LeastMoney and <= BotSeats.MaxSeatMoney, $"{amount}"));
        Assert.InRange(money[10_000], 700_000, 1_200_000);
        Assert.InRange(money[50_000], 4_500_000, 5_500_000);
        Assert.InRange(money[90_000], 22_000_000, 32_000_000);
        Assert.InRange(money[99_000], 80_000_000, 130_000_000);

        // A roster larger than the table: guests come and go. One who comes brings its own; one who stays keeps what it has.
        var table = new Table(bots: 200);
        var random = new Random(3);
        var last = new Dictionary<long, long>();
        var came = 0;
        var stayed = 0;
        for (long id = 1; id <= 60; id++)
        {
            var round = new SicboRoundRecord(
                id, id, SicboRoundStatus.Settled, 1_000, RoundSchedule.Measured.TimesFrom(Evening, false), null, null, null,
                new RoundDraw(new Dice(1 + random.Next(6), 1 + random.Next(6), 1 + random.Next(6)), null, new string('b', Commitment.KeyRLength), new string('a', Commitment.KeyLength)), Md5: string.Empty, Steered: false);
            table.Shown.Begin(round, round.Times.Betting);
            foreach (var guest in table.Room.Guests())
            {
                if (last.TryGetValue(guest.PlayerId, out var kept))
                {
                    Assert.Equal(kept, guest.Money);
                    stayed++;
                }
                else
                {
                    Assert.Equal(SicboVirtualTable.InitialMoney(guest.PlayerId), guest.Money);
                    came += id > 1 ? 1 : 0;
                }
            }

            table.Shown.Close(round.Id);
            table.Shown.Paid(round);
            last = table.Room.Guests().ToDictionary(guest => guest.PlayerId, guest => guest.Money);
        }

        Assert.True(came > 100 && stayed > 1_000, $"{came} came, {stayed} stayed");
    }

    [Fact]
    public void A_host_that_first_sees_a_round_in_its_middle_tells_only_what_comes_after()
    {
        var early = new Table();
        var late = new Table();
        var round = Round(3, new Dice(1, 2, 3), null);

        // The same round on two hosts: one from its start, one from ten seconds into betting.
        early.Shown.Begin(round, round.Times.Betting);
        late.Shown.Begin(round, round.Times.Betting + TimeSpan.FromSeconds(10));
        var beforeTen = early.Shown.Take(round, round.Times.Betting + TimeSpan.FromSeconds(10));

        // Begun again (the narrator's step failed after it began the round): the round stands, counted once.
        late.Shown.Begin(round, round.Times.Betting + TimeSpan.FromSeconds(10));

        // What came before is counted — in the totals and the guests' money — never told.
        Assert.NotEmpty(beforeTen.Crowd);
        Assert.Equal(SicboFrames.GateAmounts(early.Shown.Totals(new Dictionary<int, long>())), SicboFrames.GateAmounts(late.Shown.Totals(new Dictionary<int, long>())));
        Assert.Equal(early.Room.Seats().Select(seat => seat.Money), late.Room.Seats().Select(seat => seat.Money));
        var next = round.Times.Betting + TimeSpan.FromSeconds(10.5);
        Assert.Equal(Text(early.Shown.Take(round, next)), Text(late.Shown.Take(round, next)));
        Assert.Empty(late.Shown.Take(round, next).Crowd);
    }

    [Fact]
    public void A_refunded_round_gives_the_guests_their_stakes_back()
    {
        var table = new Table();
        var round = Round(4, new Dice(2, 2, 2), null);
        table.Shown.Begin(round, round.Times.Betting);
        var before = table.Room.Guests().ToDictionary(guest => guest.PlayerId, guest => guest.Money);
        table.Shown.Close(round.Id);
        Assert.NotEmpty(table.Shown.Bets(round.Id).Guests);
        Assert.NotEqual(before, table.Room.Guests().ToDictionary(guest => guest.PlayerId, guest => guest.Money));

        table.Shown.Refunded(round.Id);
        table.Shown.Refunded(round.Id);
        table.Shown.Paid(round);

        Assert.Equal(before, table.Room.Guests().ToDictionary(guest => guest.PlayerId, guest => guest.Money));
    }

    [Fact]
    public void With_the_virtual_table_off_the_table_shows_its_players_alone()
    {
        var table = new Table(enabled: false);
        var round = Round(5, new Dice(1, 2, 3), null);
        table.Room.Join(PlayerId, "player1", new PlayerBalances(PlayerId, 10_000_000, 1, 0, 1));
        var players = new Dictionary<int, long> { [3] = 10_000 };

        table.Shown.Begin(round, round.Times.Betting);
        var shown = table.Shown.Take(round, round.Times.Closes);
        table.Shown.Close(round.Id);

        Assert.Equal([PlayerId], table.Room.Seats().Select(seat => seat.PlayerId));
        Assert.Equal(0, table.Room.GuestCount);
        Assert.Same(SicboShownBets.None, shown);
        Assert.Same(players, table.Shown.Totals(players));
        Assert.Empty(table.Shown.Bets(round.Id).Guests);
        Assert.Equal(0, table.Crowd.Audience(Evening));
    }

    /// <summary>A round opening at the evening peak (a minute per id), on the live schedule, with its result.</summary>
    private static SicboRoundRecord Round(long id, Dice dice, RoundBonus? bonus) => new(
        id,
        id,
        SicboRoundStatus.Settled,
        1_000,
        RoundSchedule.Measured.TimesFrom(Evening.AddMinutes(id), bonus is not null),
        null,
        null,
        null,
        new RoundDraw(dice, bonus, new string('b', Commitment.KeyRLength), new string('a', Commitment.KeyLength)), Md5: string.Empty, Steered: false);

    /// <summary>A winning gate's return on <paramref name="gate"/> per coin: its rate, times the bonus on it.</summary>
    private static long Times(SicboRoundRecord round, int gate) =>
        Paytable.ReturnMultiple(Gates.Of(gate), round.Draw.Dice) * (round.Draw.Bonus is { } bonus && bonus.GateId == gate ? bonus.Multiplier : 1);

    private static Dictionary<int, long> Add(IReadOnlyDictionary<int, long> money, SicboShownBets shown)
    {
        var total = new Dictionary<int, long>(money);
        foreach (var (gate, amount) in shown.Crowd)
        {
            total[gate] = total.GetValueOrDefault(gate) + amount;
        }

        foreach (var bet in shown.Guests)
        {
            total[bet.GateId] = total.GetValueOrDefault(bet.GateId) + bet.Amount;
        }

        return total;
    }

    private static Dictionary<int, long> Add(int gate, long amount, Dictionary<int, long> money)
    {
        money[gate] = money.GetValueOrDefault(gate) + amount;
        return money;
    }

    /// <summary>"gate:hundredths,…" (lbd, tbd) as whole coins by gate.</summary>
    private static IEnumerable<(int Gate, long Amount)> GateAmounts(string packed) =>
        packed.Split(',').Select(pair => ((int)Whole(pair.Split(':')[0]), Coins(pair.Split(':')[1])));

    private static long Whole(string text) => long.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Hundredths on the wire as whole coins.</summary>
    private static long Coins(string hundredths) => (long)(100 * decimal.Parse(hundredths, System.Globalization.CultureInfo.InvariantCulture));

    private static string Text(SicboShownBets shown) =>
        string.Join(',', shown.Crowd.OrderBy(flight => flight.Key).Select(flight => $"{flight.Key}:{flight.Value}"))
        + ";" + string.Join(',', shown.Guests.Select(bet => $"{bet.PlayerId}:{bet.GateId}:{bet.Amount}"));

    /// <summary>
    /// One host's table: its room, the crowd (40 bots unless asked — all at the table —, the virtual table on unless asked),
    /// the virtual table.
    /// </summary>
    private sealed class Table
    {
        public Table(bool enabled = true, int bots = 40)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [SicboBotOptions.EnabledKey] = enabled ? "true" : "false" })
                .Build();
            Crowd = new SicboCrowd(SicboVariants.TaiPhuGameId, SicboBotOptions.FromConfiguration(configuration), Calendar, CrowdUses.None);
            Crowd.Know([.. Enumerable.Range(1, bots).Select(id => new SicboBot(500 + id, $"bot{id}"))]);
            Room = new SicboRoom(new Cc30Clock(TimeProvider.System), SicboVariants.TaiPhuGameId);
            Shown = new SicboVirtualTable(Crowd, Room);
        }

        /// <summary>The virtual table on, its guests the crowd's <paramref name="names"/> as <paramref name="uses"/> splits them.</summary>
        public Table(CrowdUses uses, IReadOnlyList<SicboCrowdName> names)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [SicboBotOptions.EnabledKey] = "true" })
                .Build();
            Crowd = new SicboCrowd(SicboVariants.TaiPhuGameId, SicboBotOptions.FromConfiguration(configuration), Calendar, uses);
            Crowd.KnowNames(names);
            Room = new SicboRoom(new Cc30Clock(TimeProvider.System), SicboVariants.TaiPhuGameId);
            Shown = new SicboVirtualTable(Crowd, Room);
        }

        public SicboCrowd Crowd { get; }

        public SicboRoom Room { get; }

        public SicboVirtualTable Shown { get; }
    }
}
