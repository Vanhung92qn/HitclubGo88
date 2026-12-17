using Games.BauCua;
using Microsoft.Extensions.Configuration;
using Platform.Core.Time;
using Platform.GameHost.Games.BauCua;
using Platform.GameHost.Games.BauCua.FourReels;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bầu Cua's virtual table (docs/THIET-KE-BAU-CUA.md §4.11; docs/THIET-KE-BOT-CHUNG.md §3.1) against the live table it is drawn
/// to (§11): a pure plan every host draws alike, with the crowd's names the bot layer gives game 2012's seats (and a game with an
/// audience its standing guests), bets of the live table's shape, money that never goes below nothing, the seats the richest and
/// never betting below the richest standing, payments by the game's own rule. Nothing here touches a database: the table writes
/// nothing anywhere.
/// </summary>
public sealed class BauCuaVirtualTableTests
{
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    /// <summary>22:00 in Vietnam: the table near its fullest.</summary>
    private static readonly DateTimeOffset Evening = new(2026, 10, 15, 15, 0, 0, TimeSpan.Zero);

    /// <summary>21:00 in Vietnam: the evening peak (the audience full from 21 to 22h).</summary>
    private static readonly DateTimeOffset Peak = new(2026, 10, 15, 14, 0, 0, TimeSpan.Zero);

    /// <summary>04:00 in Vietnam: the small hours.</summary>
    private static readonly DateTimeOffset SmallHours = new(2026, 10, 15, 21, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// The standing guests of these tests' rounds: 500 of the crowd's names, every round — more than the ~90 the bot layer gives
    /// at the peak, so that a few come rich enough to be brought below the seats.
    /// </summary>
    private static readonly IReadOnlyList<BauCuaBot> Eligible = [.. Enumerable.Range(1, 500).Select(id => new BauCuaBot(20_000 + id, $"guest{id}"))];

    private static readonly TimeSpan Window = RoundSchedule.Default.Betting;

    /// <summary>The version's bot switches these tests read: 2012's section.</summary>
    private const string Bots = BauCuaFourReelsOptions.BotsSection;

    [Fact]
    public void A_round_is_drawn_from_its_number_the_same_on_every_host()
    {
        var once = BauCuaVirtualPlan.ForRound(777, Window, BauCuaFourReelsNarrator.BetsTold, Eligible);
        var again = BauCuaVirtualPlan.ForRound(777, Window, BauCuaFourReelsNarrator.BetsTold, Eligible);
        var next = BauCuaVirtualPlan.ForRound(778, Window, BauCuaFourReelsNarrator.BetsTold, Eligible);

        Assert.Equal(once.Guests, again.Guests);
        Assert.Equal(Text(once), Text(again));
        Assert.NotEqual(Text(once), Text(next));
        Assert.Equal(BauCuaVirtualPlan.FramesOf(Window, BauCuaFourReelsNarrator.BetsTold), once.Frames.Count);
        Assert.Equal(49, once.Frames.Count);
    }

    [Fact]
    public void Two_hosts_show_the_same_table_round_for_round()
    {
        var blue = new BauCuaVirtualTable(Crowd());
        var green = new BauCuaVirtualTable(Crowd());
        for (long gn = 1; gn <= 60; gn++)
        {
            var round = Round(gn, new Dice(Animal.Crab, Animal.Deer, (Animal)(gn % 6)));
            Begin(blue, round);
            Begin(green, round);
            Assert.Equal(blue.TakeChanges(), green.TakeChanges(), new ChangesComparer());
            Assert.Equal(blue.Take(round, round.Times.Closes), green.Take(round, round.Times.Closes));
            Assert.Equal(blue.Paid(round), green.Paid(round));
            Assert.Equal(blue.Guests, green.Guests);
        }
    }

    /// <summary>
    /// The table with the crowd's names as production gives a game with an audience (docs/THIET-KE-BOT-CHUNG.md §3.1: Crowd:Reserve
    /// 15,000; its seats 14 names for ~14 minutes, its guests 90 × the hour's fullness for ~6.4): about 104 at the evening peak and
    /// 40 in the small hours, no name both at a seat and standing nor racing in the day's top, and the eight seats changing about
    /// as the live table's did — 0.62 a round (docs/THIET-KE-BAU-CUA.md §11) — over an hour of 32-second rounds.
    /// </summary>
    [Fact]
    public async Task With_an_audience_the_crowds_names_fill_the_table_as_the_live_one_and_its_seats_change_as_its_did()
    {
        // Gid 323 only for an audience: CrowdDay.SeedPeak of 2012 is 0 today. Once the owner turns 2012's crowd on (in
        // SeedPeak), this test moves to 2012.
        const short game = 323;
        var uses = CrowdUses.From(Settings(
            ("Crowd:Reserve", "15000"),
            ($"Crowd:Uses:{game}:Seats:Size", "14"),
            ($"Crowd:Uses:{game}:Seats:StayMinutes", "14"),
            ($"Crowd:Uses:{game}:Guests:Size", "90"),
            ($"Crowd:Uses:{game}:Guests:StayMinutes", "6.4"),
            ($"Crowd:Uses:{game}:Racers:Size", "20")));
        var crowd = new BauCuaCrowd(BauCuaFourReelsOptions.Production with { GameId = game }, Options(), uses, Calendar);
        crowd.Know(ProductionNames);
        IReadOnlyList<CrowdIdentity> identities = [.. ProductionNames.Select(name => name.Identity)];

        foreach (var (from, fewest, most) in new[] { (Peak, 92.0, 116.0), (SmallHours, 32.0, 48.0) })
        {
            var racers = CrowdNames.InUse(identities, game, CrowdUseKind.Racers, from, uses, Calendar).Select(identity => identity.Id).ToHashSet();
            var table = new BauCuaVirtualTable(crowd);
            var people = 0;
            var changes = new List<int>();
            HashSet<long>? seated = null;
            for (var r = 0; r < RoundsAnHour; r++)
            {
                var round = RoundAt(r + 1, from + (RoundLength * r), new Dice((Animal)(r % 6), (Animal)((r / 6) % 6), Animal.Crab));
                var guests = await crowd.GuestsAtAsync(round, TestContext.Current.CancellationToken);
                var atSeats = guests.Seats.Select(guest => guest.PlayerId).ToHashSet();
                Assert.DoesNotContain(guests.Standing, guest => atSeats.Contains(guest.PlayerId));
                Assert.DoesNotContain(guests.Seats.Concat(guests.Standing), guest => racers.Contains(guest.PlayerId));

                table.Begin(round, round.Times.Betting, BauCuaFourReelsNarrator.BetsTold, guests, []);
                people += table.Guests.Count;
                var now = table.Guests.OrderByDescending(guest => guest.Money).ThenBy(guest => guest.PlayerId)
                    .Take(BauCuaVirtualTable.SeatCount).Select(guest => guest.PlayerId).ToHashSet();
                if (seated is not null)
                {
                    changes.Add(now.Except(seated).Count());
                }

                seated = now;
                table.Take(round, round.Times.Closes);
                table.Close(round.Id);
                table.Paid(round);
            }

            // Measured 2026-10-16: 99.9 and 42.5 people, 0.56 seat changes a round at either hour — the live table's 0.62 was
            // counted over 29 of its rounds (±0.1).
            Assert.InRange(people / (double)RoundsAnHour, fewest, most);
            Assert.InRange(changes.Average(), 0.40, 0.85);
        }
    }

    /// <summary>The table on with no name for game 2012 (Crowd:Uses:2012 unset): nobody at it, and the crowd says so.</summary>
    [Fact]
    public async Task With_no_name_for_its_game_the_table_shows_nobody_and_says_so()
    {
        var crowd = new BauCuaCrowd(BauCuaFourReelsOptions.Production, Options(), CrowdUses.None, Calendar);
        crowd.Know([.. Enumerable.Range(1, 100).Select(id => new BauCuaCrowdName(1_000_000 + id, $"crowd{id}", Peak))]);

        var guests = await crowd.GuestsAtAsync(Round(1, new Dice(Animal.Crab, Animal.Crab, Animal.Crab)), TestContext.Current.CancellationToken);

        Assert.True(crowd.Nameless);
        Assert.Empty(guests.Seats);
        Assert.Empty(guests.Standing);
        Assert.False(new BauCuaCrowd(BauCuaFourReelsOptions.Production, Options(enabled: false), CrowdUses.None, Calendar).Nameless);
    }

    [Fact]
    public async Task The_guests_bet_as_the_live_table_did_and_never_beyond_their_money()
    {
        // The seats production gives the evening's rounds: they come and go, and bring their money anew when they come back.
        var crowd = ProductionCrowd();
        var table = new BauCuaVirtualTable(crowd);
        var bettors = new List<double>();
        var entries = new List<int>();
        var amounts = new Dictionary<long, int>();
        var gates = new int[6];
        for (long gn = 1; gn <= 200; gn++)
        {
            var round = Round(gn, new Dice((Animal)(gn % 6), (Animal)((gn / 6) % 6), Animal.Gourd));
            table.Begin(round, round.Times.Betting, BauCuaFourReelsNarrator.BetsTold, await crowd.GuestsAtAsync(round, TestContext.Current.CancellationToken), []);
            var before = table.Guests.ToDictionary(guest => guest.PlayerId, guest => guest.Money);
            var bets = table.Take(round, round.Times.Closes).Concat(table.Close(round.Id)).ToList();

            Assert.All(table.Guests, guest => Assert.True(guest.Money >= 0, $"guest {guest.PlayerId} at {guest.Money}"));
            foreach (var guest in bets.GroupBy(bet => bet.PlayerId))
            {
                Assert.True(guest.Sum(bet => bet.Amount) <= before[guest.Key], $"guest {guest.Key} bet more than it had");
                entries.Add(guest.Count());
            }

            foreach (var bet in bets)
            {
                amounts[bet.Amount] = amounts.GetValueOrDefault(bet.Amount) + 1;
                gates[bet.Gate]++;
            }

            bettors.Add((double)bets.Select(bet => bet.PlayerId).Distinct().Count() / table.Guests.Count);
            table.Paid(round);
        }

        // The live table: 57 % of those with money bet a round, 4 entries a bettor (median), 1K/10K/5K the most told amounts,
        // the gates about even by entries (Cua a little more). 2012's guests are its seats, every one with money: about 57 %.
        Assert.InRange(bettors.Average(), BauCuaLiveShape.BetChance - 0.07, BauCuaLiveShape.BetChance + 0.07);
        Assert.InRange(entries.Order().ElementAt(entries.Count / 2), 3, 5);
        Assert.All(amounts.Keys, amount => Assert.Contains(amount, BauCuaLiveShape.EntryAmounts.Select(entry => entry.Amount)));
        Assert.Equal([1_000L, 10_000L, 5_000L], amounts.OrderByDescending(entry => entry.Value).Take(3).Select(entry => entry.Key));
        Assert.All(gates, count => Assert.InRange((double)count / gates.Sum(), 0.12, 0.24));
    }

    /// <summary>
    /// The jackpot's close reads the table once a round, from the driver (docs/THIET-KE-HU.md "Bầu Cua theo Mô hình A"): what it
    /// shows staked by the close — mid-round, the frames still to come counted as the close will count them — on copies,
    /// nothing changed: exactly the stakes the table ends the round with, on each gate the names it shows there.
    /// </summary>
    [Fact]
    public async Task The_jackpots_view_of_a_rounds_close_is_exactly_what_the_table_ends_it_with_and_changes_nothing()
    {
        var crowd = ProductionCrowd();
        var table = new BauCuaVirtualTable(crowd);
        for (long gn = 1; gn <= 40; gn++)
        {
            var round = Round(gn, new Dice((Animal)(gn % 6), (Animal)((gn / 6) % 6), Animal.Gourd));
            table.Begin(round, round.Times.Betting, BauCuaFourReelsNarrator.BetsTold, await crowd.GuestsAtAsync(round, TestContext.Current.CancellationToken), []);
            // Half-way: some frames told, the rest to come.
            table.Take(round, round.Times.Betting + ((round.Times.Closes - round.Times.Betting) / 2));
            var money = table.Guests.ToDictionary(guest => guest.PlayerId, guest => guest.Money);

            var shown = table.ShownToTheClose(round.Id);

            Assert.Equal(money, table.Guests.ToDictionary(guest => guest.PlayerId, guest => guest.Money));
            Assert.Equal(shown, table.ShownToTheClose(round.Id), JackpotCloseComparer.Instance);
            table.Close(round.Id);
            var ended = table.Guests.Select(guest => (guest.PlayerId, Stakes: table.StakesOf(guest.PlayerId))).Where(guest => guest.Stakes.Count > 0).ToList();
            Assert.Equal(ended.Sum(guest => guest.Stakes.Values.Sum()), shown.VirtualStake);
            for (var gate = 0; gate < Gates.Count; gate++)
            {
                var onGate = ended.Where(guest => guest.Stakes.ContainsKey(gate)).ToDictionary(guest => guest.PlayerId, guest => guest.Stakes[gate]);
                Assert.Equal(onGate, (shown.NamesByGate.GetValueOrDefault(gate) ?? []).ToDictionary(name => name.PlayerId, name => name.Amount));
            }

            Assert.Same(JackpotClose.Nothing, table.ShownToTheClose(round.Id + 1));
            table.Paid(round);
        }
    }

    private sealed class JackpotCloseComparer : IEqualityComparer<JackpotClose>
    {
        public static readonly JackpotCloseComparer Instance = new();

        public bool Equals(JackpotClose? x, JackpotClose? y) =>
            x is not null && y is not null && x.VirtualStake == y.VirtualStake
            && x.NamesByGate.Count == y.NamesByGate.Count
            && x.NamesByGate.All(gate => y.NamesByGate.TryGetValue(gate.Key, out var other) && gate.Value.SequenceEqual(other));

        public int GetHashCode(JackpotClose obj) => obj.VirtualStake.GetHashCode();
    }

    [Fact]
    public void A_round_pays_the_guests_by_the_games_rule_once_and_a_refund_gives_their_stakes_back()
    {
        var table = new BauCuaVirtualTable(Crowd());
        var dice = new Dice(Animal.Deer, Animal.Deer, Animal.Crab);
        var round = Round(9, dice);
        Begin(table, round);
        table.Take(round, round.Times.Closes);
        table.Close(round.Id);
        var staked = table.Guests.ToDictionary(guest => guest.PlayerId, guest => table.StakesOf(guest.PlayerId));
        var before = table.Guests.ToDictionary(guest => guest.PlayerId, guest => guest.Money);

        var paid = table.Paid(round);

        Assert.NotEmpty(paid);
        foreach (var payment in paid)
        {
            var stakes = staked[payment.PlayerId];
            Assert.Equal(stakes.Values.Sum(), payment.Staked);
            Assert.Equal(stakes.Sum(stake => stake.Value * Paytable.ReturnMultiple((Animal)stake.Key, dice)), payment.Returned);
            Assert.Equal(before[payment.PlayerId] + payment.Returned, table.Guests.Single(guest => guest.PlayerId == payment.PlayerId).Money);
        }

        Assert.Empty(table.Paid(round));

        var voided = Round(10, dice);
        Begin(table, voided);
        table.Take(voided, voided.Times.Closes);
        var held = table.Guests.ToDictionary(guest => guest.PlayerId, guest => guest.Money + table.StakesOf(guest.PlayerId).Values.Sum());
        table.Refunded(voided.Id);
        Assert.All(table.Guests, guest => Assert.Equal(held[guest.PlayerId], guest.Money));
    }

    [Fact]
    public void With_its_switch_off_the_table_has_no_guest_no_bet_and_no_money()
    {
        var table = new BauCuaVirtualTable(Crowd());
        var first = Round(1, new Dice(Animal.Crab, Animal.Crab, Animal.Crab));
        Begin(table, first);
        Assert.NotEmpty(table.Guests);

        var offTable = new BauCuaVirtualTable(Crowd(enabled: false));
        Begin(offTable, first);
        Assert.Empty(offTable.Guests);
        Assert.Empty(offTable.Take(first, first.Times.Closes));
        Assert.Equal([0L, 0L, 0L, 0L, 0L, 0L], offTable.Totals);
    }

    /// <summary>
    /// A seat's name holds 20 to 200 million when it comes (owner, 2026-10-16: Bầu Cua's seats, choice A), spread evenly in
    /// log — about as many under 63 million (the band's middle in log) as over —, in whole thousands, the same from its id.
    /// </summary>
    [Fact]
    public void A_seats_name_comes_with_20_to_200_million_spread_evenly_in_log()
    {
        var money = Enumerable.Range(1, 10_000).Select(id => BauCuaVirtualPlan.SeatMoney(500_000 + id)).ToList();

        Assert.All(money, amount => Assert.True(amount is >= BauCuaVirtualPlan.SeatLeast and <= BauCuaVirtualPlan.SeatMost && amount % 1_000 == 0, $"{amount}"));
        Assert.InRange(money.Count(amount => amount < 63_245_000) / 10_000.0, 0.47, 0.53);
        Assert.InRange(money.Count(amount => amount < 31_700_000) / 10_000.0, 0.17, 0.23);
        Assert.Equal(BauCuaVirtualPlan.SeatMoney(500_001), BauCuaVirtualPlan.SeatMoney(500_001));
    }

    /// <summary>
    /// The crowd's names for every seat and guest (docs/THIET-KE-BOT-CHUNG.md §3.1; owner, 2026-10-16): a seat's name comes with
    /// the seats' money and keeps it at the table, down by its bets and up by what they win; the standing guests stand below
    /// the poorest of them — one that came richer, or won past one, from the next round's start.
    /// </summary>
    [Fact]
    public void Seat_names_come_with_the_seats_money_and_the_standing_guests_stand_below_the_poorest_of_them()
    {
        var table = new BauCuaVirtualTable(Crowd());
        IReadOnlyList<BauCuaBot> seats = [.. Enumerable.Range(0, 14).Select(i => new BauCuaBot(90_000 + i, $"seat{i}"))];
        var first = Round(1, new Dice(Animal.Crab, Animal.Fish, Animal.Deer));
        Begin(table, first, seats);

        var money = table.Guests.ToDictionary(guest => guest.PlayerId, guest => guest.Money);
        Assert.All(seats, seat => Assert.Equal(BauCuaVirtualPlan.SeatMoney(seat.PlayerId), money[seat.PlayerId]));
        var poorestSeat = seats.Min(seat => money[seat.PlayerId]);
        var standing = table.Guests.Where(guest => guest.PlayerId < 90_000).ToList();
        Assert.True(standing.Count > 50, $"{standing.Count} standing guests");
        // Some came richer than the poorest seat's name: brought below it.
        Assert.Contains(standing, guest => BauCuaVirtualPlan.InitialMoney(guest.PlayerId) > poorestSeat);
        Assert.All(standing, guest => Assert.True(guest.Money < poorestSeat && guest.Money % 1_000 == 0, $"{guest.PlayerId} at {guest.Money}"));

        for (long gn = 2; gn <= 60; gn++)
        {
            var round = Round(gn, new Dice((Animal)(gn % 6), (Animal)((gn * 5) % 6), Animal.Rooster));
            var before = table.Guests.ToDictionary(guest => guest.PlayerId, guest => guest.Money);
            Begin(table, round, seats);
            var poorest = seats.Min(seat => table.Guests.Single(guest => guest.PlayerId == seat.PlayerId).Money);
            Assert.All(table.Guests.Where(guest => guest.PlayerId < 90_000), guest => Assert.True(guest.Money < poorest, $"{guest.PlayerId} at {guest.Money}, a seat's name at {poorest}"));
            Assert.All(seats, seat => Assert.Equal(before.GetValueOrDefault(seat.PlayerId, BauCuaVirtualPlan.SeatMoney(seat.PlayerId)), table.Guests.Single(guest => guest.PlayerId == seat.PlayerId).Money));
            table.Take(round, round.Times.Closes);
            table.Close(round.Id);
            table.Paid(round);
        }
    }

    /// <summary>
    /// The seats as the client fills them at START_GAME — the eight richest listed, a player watching or a guest alike — and
    /// no seated guest betting below the richest left standing: while bets are taken nobody standing is shown richer than a
    /// seat. A player richer than every guest takes a seat, and the eighth guest stands.
    /// </summary>
    [Fact]
    public void The_eight_richest_sit_and_none_of_them_bets_below_the_richest_left_standing()
    {
        foreach (var playersGold in new long[][] { [], [30_000_000], [5_000_000_000, 1_000] })
        {
            var table = new BauCuaVirtualTable(Crowd());
            IReadOnlyList<BauCuaBot> seats = [.. Enumerable.Range(0, 11).Select(i => new BauCuaBot(90_000 + i, $"seat{i}"))];
            var seatedBets = 0;
            for (long gn = 1; gn <= 120; gn++)
            {
                var round = Round(gn, new Dice((Animal)(gn % 6), (Animal)((gn / 3) % 6), (Animal)((gn / 7) % 6)));
                Begin(table, round, seats, playersGold);
                var everybody = table.Guests.Select(guest => (Guest: guest.PlayerId, guest.Money))
                    .Concat(playersGold.Select(gold => (Guest: 0L, Money: gold)))
                    .OrderByDescending(person => person.Money).ThenBy(person => person.Guest).ToList();
                var seated = everybody.Take(BauCuaVirtualTable.SeatCount).Where(person => person.Guest != 0).Select(person => person.Guest).ToHashSet();
                var standing = everybody.Skip(BauCuaVirtualTable.SeatCount).Max(person => person.Money);
                Assert.Equal(BauCuaVirtualTable.SeatCount - playersGold.Count(gold => gold > standing), seated.Count);

                var bets = table.Take(round, round.Times.Closes).Concat(table.Close(round.Id)).ToList();
                seatedBets += bets.Count(bet => seated.Contains(bet.PlayerId));
                Assert.All(table.Guests.Where(guest => seated.Contains(guest.PlayerId)), guest =>
                    Assert.True(guest.Money >= standing, $"seated {guest.PlayerId} at {guest.Money}, the richest standing at {standing}"));
                table.Paid(round);
            }

            // The seats bet still: a floor, not a ban.
            Assert.True(seatedBets > 100, $"{seatedBets} bets from the seats");
        }
    }

    [Fact]
    public void The_switches_are_off_unless_set_and_the_chat_and_the_top_only_ever_with_the_table()
    {
        Assert.False(BauCuaBotOptions.FromConfiguration(Settings(), Bots).Enabled);
        var on = BauCuaBotOptions.FromConfiguration(Settings((Bots + ":Enabled", "true"), (Bots + ":ChatEnabled", "true")), Bots);
        Assert.True(on.Enabled);
        Assert.True(on.ChatEnabled);
        Assert.False(on.VirtualTopEnabled);
        Assert.Equal(BauCuaBotOptions.DefaultChatPerHour, on.ChatPerHour);

        var tableOff = BauCuaBotOptions.FromConfiguration(Settings((Bots + ":ChatEnabled", "true"), (Bots + ":VirtualTopEnabled", "true")), Bots);
        Assert.False(tableOff.ChatEnabled);
        Assert.False(tableOff.VirtualTopEnabled);
        Assert.Throws<InvalidOperationException>(() => BauCuaBotOptions.FromConfiguration(Settings((Bots + ":Enabled", "yes")), Bots));
    }

    /// <summary>
    /// A round begun at its betting's start with the 500 standing (<see cref="Eligible"/>) and the names for the
    /// <paramref name="seats"/>, beside the players watching with <paramref name="playersGold"/>.
    /// </summary>
    private static void Begin(BauCuaVirtualTable table, BauCuaRoundRecord round, IReadOnlyList<BauCuaBot>? seats = null, IReadOnlyCollection<long>? playersGold = null) =>
        table.Begin(
            round,
            round.Times.Betting,
            BauCuaFourReelsNarrator.BetsTold,
            new BauCuaTableGuests(seats ?? [], Eligible),
            playersGold ?? []);

    /// <summary>The table on (or off), with no crowd names of its own: these tests give each round its guests.</summary>
    private static BauCuaCrowd Crowd(bool enabled = true) => new(BauCuaFourReelsOptions.Production, Options(enabled), CrowdUses.None, Calendar);

    private static BauCuaBotOptions Options(bool enabled = true) =>
        BauCuaBotOptions.FromConfiguration(Settings((Bots + ":Enabled", enabled ? "true" : "false")), Bots);

    /// <summary>
    /// The crowd's names split for game 2012 as production can split them (docs/THIET-KE-BOT-CHUNG.md §2.1): its seats alone —
    /// 2012 has no audience curve (CrowdDay), so no standing guest.
    /// </summary>
    private static readonly CrowdUses ProductionUses = CrowdUses.From(Settings(
        ("Crowd:Reserve", "15000"),
        ("Crowd:Uses:2012:Seats:Size", "14"),
        ("Crowd:Uses:2012:Seats:StayMinutes", "14")));

    /// <summary>Production's 15,000 crowd names.</summary>
    private static readonly IReadOnlyList<BauCuaCrowdName> ProductionNames =
        [.. Enumerable.Range(1, 15_000).Select(id => new BauCuaCrowdName(1_000_000 + id, $"crowd{id}", Peak.AddDays(-30)))];

    /// <summary>A crowd with the table on that knows production's names, split as on production.</summary>
    private static BauCuaCrowd ProductionCrowd()
    {
        var crowd = new BauCuaCrowd(BauCuaFourReelsOptions.Production, Options(), ProductionUses, Calendar);
        crowd.Know(ProductionNames);
        return crowd;
    }

    /// <summary>A round at Bầu Cua's pace, start to end (32 s).</summary>
    private static readonly TimeSpan RoundLength = RoundSchedule.Default.TimesFrom(Peak).Ends - Peak;

    /// <summary>The rounds of an hour at that pace.</summary>
    private static readonly int RoundsAnHour = (int)(TimeSpan.FromHours(1) / RoundLength);

    private static IConfiguration Settings(params (string Key, string Value)[] settings) =>
        new ConfigurationBuilder().AddInMemoryCollection(settings.Select(setting => new KeyValuePair<string, string?>(setting.Key, setting.Value))).Build();

    private static BauCuaRoundRecord Round(long gn, Dice dice) => RoundAt(gn, Evening.AddSeconds(32 * gn), dice);

    private static BauCuaRoundRecord RoundAt(long gn, DateTimeOffset opens, Dice dice) =>
        new(gn, gn, BauCuaRoundStatus.Settled, 1_000, RoundSchedule.Default.TimesFrom(opens), null, null, null, dice);

    private static string Text(BauCuaVirtualRound round) =>
        string.Join('|', round.Frames.Select(frame => string.Join(',', frame.Select(bet => $"{bet.PlayerId}:{bet.Gate}:{bet.Amount}"))));

    private sealed class ChangesComparer : IEqualityComparer<(IReadOnlyList<BauCuaGuest> Arrived, IReadOnlyList<long> Left)>
    {
        public bool Equals((IReadOnlyList<BauCuaGuest> Arrived, IReadOnlyList<long> Left) x, (IReadOnlyList<BauCuaGuest> Arrived, IReadOnlyList<long> Left) y) =>
            x.Arrived.SequenceEqual(y.Arrived) && x.Left.SequenceEqual(y.Left);

        public int GetHashCode((IReadOnlyList<BauCuaGuest> Arrived, IReadOnlyList<long> Left) obj) => obj.Arrived.Count;
    }
}
