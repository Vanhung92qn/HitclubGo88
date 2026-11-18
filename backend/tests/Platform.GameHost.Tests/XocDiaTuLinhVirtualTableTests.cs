using Games.XocDia;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.XocDia;
using Platform.GameHost.Games.XocDia.TuLinh;
using Platform.Infrastructure.Games.XocDia;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// The virtual table of the four rooms on one host (docs/THIET-KE-XOC-DIA.md §4.12, THIET-KE-BOT-CHUNG.md §3.1): off — or with no
/// crowd name set aside for game 14 — every room is only its players; on, its guests are the crowd names game 14 holds, one room
/// each — Hoàng Kim Long's seat candidates with money of the seats' band, a small room's regulars and every standing guest with
/// the room's, Hoàng Kim Long's below its seats; every room's eight seats full at any hour —
/// going down by their clicks and up by what the round's own coins pay them, once; the room's totals are the players' and what
/// the table counted; a host that first sees a round in its middle tells only what comes after.
/// </summary>
public sealed class XocDiaTuLinhVirtualTableTests
{
    private static readonly DateTimeOffset T0 = XocDiaTuLinhGuestsTests.Peak;
    private static readonly TimeSpan RoundLength = TimeSpan.FromSeconds(33);

    [Fact]
    public void Off_the_rooms_have_only_their_players()
    {
        var table = Table(enabled: false);
        var round = Round(1, XocDiaTuLinhRoom.HoangKimLong, T0);
        table.Begin(XocDiaTuLinhRoom.HoangKimLong, round, T0, []);

        Assert.Empty(table.Guests(XocDiaTuLinhRoom.HoangKimLong));
        Assert.Same(XocDiaShownBets.None, table.Take(XocDiaTuLinhRoom.HoangKimLong, round, round.Times.Closes));
        var players = new Dictionary<int, long> { [2] = 5_000 };
        Assert.Same(players, table.Totals(XocDiaTuLinhRoom.HoangKimLong, players));
        Assert.Equal(0, table.Audience(T0));

        // Switched on with no crowd name set aside for game 14, it stays off: it shows no name another game may show.
        Assert.False(new XocDiaTuLinhVirtualTable(XocDiaTuLinhOptions.Production, true, CrowdUses.None, XocDiaTuLinhGuestsTests.Calendar).Enabled);
    }

    /// <summary>
    /// One name in one place at a time (owner, 2026-10-16): the guests of the four rooms, whose rounds open together, are names
    /// game 14 holds at the opening — none another game holds — and none is in two rooms.
    /// </summary>
    [Fact]
    public void Only_names_game_14_holds_are_guests_and_each_of_one_room()
    {
        var table = Table();
        for (var round = 0; round < 40; round++)
        {
            var opens = T0 + (RoundLength * round);
            var seen = new List<long>();
            foreach (var room in XocDiaTuLinhOptions.AllRooms)
            {
                table.Begin(room, Round((round * 4) + (long)room + 1, room, opens), opens, []);
                seen.AddRange(table.Guests(room).Select(guest => guest.Guest.PlayerId));
            }

            Assert.NotEmpty(seen);
            Assert.Equal(seen.Count, seen.Distinct().Count());
            Assert.All(seen, id => Assert.Equal(14, CrowdNames.HeldBy(id, opens, Uses, XocDiaTuLinhGuestsTests.Calendar)?.GameId));
        }
    }

    /// <summary>
    /// A standing guest comes with money of its room's band, spread — not heaped on a bound (§3.1, check 7) — Hoàng Kim Long's
    /// below its seats; a seat candidate of Hoàng Kim Long with money of the seats' band, 100–200 million, around 140.
    /// </summary>
    [Theory]
    [InlineData(XocDiaTuLinhRoom.HoangKimLong, 5_000_000, 99_999_000, 38_000_000, 47_000_000)]
    [InlineData(XocDiaTuLinhRoom.HaiHuyenVu, 1_000_000, 20_000_000, 3_500_000, 4_500_000)]
    public void A_standing_guest_comes_with_money_of_the_rooms_band(XocDiaTuLinhRoom room, long least, long most, long medianLow, long medianHigh)
    {
        List<long> money = [.. Enumerable.Range(1, 10_000).Select(id => XocDiaTuLinhVirtualTable.InitialMoney(room, id))];

        Assert.All(money, value => Assert.InRange(value, least, most));
        Assert.All(money, value => Assert.Equal(0, value % 1_000));
        Assert.InRange(money.Order().ElementAt(money.Count / 2), medianLow, medianHigh);
        Assert.True(money.Count(value => value == least || value == most) < money.Count / 500, "money heaps on the band's bounds");
    }

    [Fact]
    public void A_seat_candidate_of_Hoang_Kim_Long_comes_with_money_of_the_seats_band()
    {
        List<long> money = [.. Enumerable.Range(1, 10_000).Select(id => XocDiaTuLinhVirtualTable.CandidateMoney(id))];

        Assert.All(money, value => Assert.InRange(value, 100_000_000, 200_000_000));
        Assert.All(money, value => Assert.Equal(0, value % 1_000));
        Assert.InRange(money.Order().ElementAt(money.Count / 2), 130_000_000, 150_000_000);
        Assert.True(money.Count(value => value is 100_000_000 or 200_000_000) < money.Count / 500, "money heaps on the seats' bounds");
    }

    /// <summary>A seat name comes with Hoàng Kim Long's seats' band there, and in a small room — its regulars — with the room's own.</summary>
    [Fact]
    public void A_seat_name_comes_with_Hoang_Kim_Longs_seats_band_or_a_small_rooms_own()
    {
        Assert.All(Enumerable.Range(1, 1_000), id =>
        {
            Assert.Equal(XocDiaTuLinhVirtualTable.CandidateMoney(id), XocDiaTuLinhVirtualTable.SeatNameMoney(XocDiaTuLinhRoom.HoangKimLong, id));
            Assert.All([XocDiaTuLinhRoom.HoaChuTuoc, XocDiaTuLinhRoom.HaiHuyenVu, XocDiaTuLinhRoom.PhongBachHo], room =>
                Assert.Equal(XocDiaTuLinhVirtualTable.InitialMoney(room, id), XocDiaTuLinhVirtualTable.SeatNameMoney(room, id)));
        });
    }

    /// <summary>
    /// Every room's eight seats are full at any hour (owner, 2026-10-16: "ghế không được trống"), round after round — the quietest
    /// as the fullest: a small room's regulars are there whatever the audience.
    /// </summary>
    [Fact]
    public void Every_rooms_eight_seats_are_full_at_any_hour()
    {
        foreach (var start in new[] { XocDiaTuLinhGuestsTests.Peak, XocDiaTuLinhGuestsTests.Quiet })
        {
            var table = Table();
            for (var k = 0; k < 120; k++)
            {
                var opened = BeginAll(table, start + (RoundLength * k), k);
                Assert.All(XocDiaTuLinhOptions.AllRooms, room => Assert.True(
                    table.Guests(room).Count >= XocDiaTuLinhVirtualTable.Seats, $"{room} at {start + (RoundLength * k):u}: {table.Guests(room).Count} guests"));
                SettleAll(table, opened);
            }
        }
    }

    /// <summary>
    /// A guest's clicks come out of its money as they are told; the round's own coins pay it back once — through the game's
    /// rules, its winning positions' returns — and a second payout of the same round changes nothing.
    /// </summary>
    [Fact]
    public void A_guests_clicks_lower_its_money_and_the_rounds_coins_pay_it_once()
    {
        var table = Table();
        var round = Round(7, XocDiaTuLinhRoom.HoangKimLong, T0, CoinFace.White, CoinFace.White, CoinFace.Red, CoinFace.Red);
        table.Begin(XocDiaTuLinhRoom.HoangKimLong, round, T0, []);
        var before = table.Guests(XocDiaTuLinhRoom.HoangKimLong).ToDictionary(guest => guest.Guest.PlayerId, guest => guest.Money);

        var told = table.Take(XocDiaTuLinhRoom.HoangKimLong, round, round.Times.BettingStarts + TimeSpan.FromSeconds(10)).Guests.ToList();
        told.AddRange(table.Close(XocDiaTuLinhRoom.HoangKimLong, round.Id).Guests);
        Assert.NotEmpty(told);
        foreach (var guest in told.GroupBy(click => click.PlayerId))
        {
            Assert.Equal(before[guest.Key] - guest.Sum(click => click.Amount), table.MoneyOf(XocDiaTuLinhRoom.HoangKimLong, guest.Key));
        }

        var outcomes = table.Paid(XocDiaTuLinhRoom.HoangKimLong, round);
        var settled = RoundRules.Settle(told, round.Draw.Coins);
        Assert.Equal(settled.Players, outcomes);
        foreach (var guest in settled.Players)
        {
            Assert.Equal(
                Math.Min(XocDiaTuLinhVirtualShape.Of(XocDiaTuLinhRoom.HoangKimLong).MostMoney, before[guest.PlayerId] - guest.Stake + guest.Returned),
                table.MoneyOf(XocDiaTuLinhRoom.HoangKimLong, guest.PlayerId));
        }

        var paid = table.Guests(XocDiaTuLinhRoom.HoangKimLong).ToDictionary(guest => guest.Guest.PlayerId, guest => guest.Money);
        Assert.Empty(table.Paid(XocDiaTuLinhRoom.HoangKimLong, round));
        Assert.Equal(paid, table.Guests(XocDiaTuLinhRoom.HoangKimLong).ToDictionary(guest => guest.Guest.PlayerId, guest => guest.Money));
    }

    [Fact]
    public void A_refund_gives_the_guests_their_stakes_back_once()
    {
        var table = Table();
        var round = Round(8, XocDiaTuLinhRoom.HoangKimLong, T0);
        table.Begin(XocDiaTuLinhRoom.HoangKimLong, round, T0, []);
        var before = table.Guests(XocDiaTuLinhRoom.HoangKimLong).ToDictionary(guest => guest.Guest.PlayerId, guest => guest.Money);
        table.Close(XocDiaTuLinhRoom.HoangKimLong, round.Id);

        table.Refunded(XocDiaTuLinhRoom.HoangKimLong, round.Id);
        table.Refunded(XocDiaTuLinhRoom.HoangKimLong, round.Id);

        Assert.Equal(before, table.Guests(XocDiaTuLinhRoom.HoangKimLong).ToDictionary(guest => guest.Guest.PlayerId, guest => guest.Money));
    }

    [Fact]
    public void A_rooms_totals_are_its_players_and_what_the_table_counted()
    {
        var table = Table();
        var round = Round(9, XocDiaTuLinhRoom.HoaChuTuoc, T0);
        table.Begin(XocDiaTuLinhRoom.HoaChuTuoc, round, T0, []);
        var shown = table.Close(XocDiaTuLinhRoom.HoaChuTuoc, round.Id);
        var players = new Dictionary<int, long> { [(int)Gate.Even] = 10_000, [(int)Gate.DoublePair] = 3_000 };

        var totals = table.Totals(XocDiaTuLinhRoom.HoaChuTuoc, players);

        foreach (var eid in Enumerable.Range(0, 7))
        {
            Assert.Equal(
                players.GetValueOrDefault(eid) + shown.Crowd.GetValueOrDefault(eid) + shown.Guests.Where(click => click.GateId == eid).Sum(click => click.Amount),
                totals.GetValueOrDefault(eid));
        }
    }

    /// <summary>A host that first sees a round in its middle counts what was bet before without telling it: it tells only what comes after.</summary>
    [Fact]
    public void A_host_that_first_sees_a_round_in_its_middle_tells_only_what_comes_after()
    {
        var round = Round(10, XocDiaTuLinhRoom.HoangKimLong, T0);
        var middle = round.Times.BettingStarts + TimeSpan.FromSeconds(10);
        var late = Table();
        late.Begin(XocDiaTuLinhRoom.HoangKimLong, round, middle, []);
        var whole = Table();
        whole.Begin(XocDiaTuLinhRoom.HoangKimLong, round, T0, []);
        var early = whole.Take(XocDiaTuLinhRoom.HoangKimLong, round, middle);

        Assert.Same(XocDiaShownBets.None, late.Take(XocDiaTuLinhRoom.HoangKimLong, round, middle));
        Assert.Equal(whole.Totals(XocDiaTuLinhRoom.HoangKimLong, new Dictionary<int, long>()), late.Totals(XocDiaTuLinhRoom.HoangKimLong, new Dictionary<int, long>()));
        Assert.NotEmpty(early.Crowd);
        Assert.Equal(whole.Close(XocDiaTuLinhRoom.HoangKimLong, round.Id).Crowd, late.Close(XocDiaTuLinhRoom.HoangKimLong, round.Id).Crowd);
    }

    /// <summary>
    /// The room's richest sit, a player or a guest alike (owner, 2026-10-14): a player richer than every guest takes a seat, so
    /// the eighth guest clicks no more; and no seated guest's clicks take it below the richest player left standing.
    /// </summary>
    [Fact]
    public void The_rooms_richest_sit_a_player_or_a_guest_alike_and_no_seat_bets_below_a_player_standing()
    {
        var round = Round(12, XocDiaTuLinhRoom.HoangKimLong, T0);
        var probe = Table();
        probe.Begin(XocDiaTuLinhRoom.HoangKimLong, round, T0, []);
        var guests = probe.Guests(XocDiaTuLinhRoom.HoangKimLong);
        Assert.True(guests.Count > XocDiaTuLinhVirtualTable.Seats, $"{guests.Count} guests");
        // A player poorer than the seventh guest and richer than the eighth: once the rich one sits, it is the first to stand.
        var standing = guests[6].Money - XocDiaTuLinhChips.Smallest;
        Assert.True(standing > guests[7].Money, $"the seventh guest holds {guests[6].Money}, the eighth {guests[7].Money}");

        var table = Table();
        table.Begin(XocDiaTuLinhRoom.HoangKimLong, round, T0, [new XocDiaPerson(1_000_001, "rich", 1_000_000_000_000), new XocDiaPerson(1_000_002, "standing", standing)]);
        var clicks = table.Close(XocDiaTuLinhRoom.HoangKimLong, round.Id).Guests;

        var seated = guests.Take(XocDiaTuLinhVirtualTable.Seats - 1).Select(guest => guest.Guest.PlayerId).ToHashSet();
        Assert.NotEmpty(clicks);
        Assert.All(clicks, click => Assert.Contains(click.PlayerId, seated));
        Assert.All(clicks.GroupBy(click => click.PlayerId), guest => Assert.True(
            table.MoneyOf(XocDiaTuLinhRoom.HoangKimLong, guest.Key) >= standing,
            $"guest {guest.Key} went down to {table.MoneyOf(XocDiaTuLinhRoom.HoangKimLong, guest.Key)}, below the player standing at {standing}"));
    }

    /// <summary>A guest that stays in its room from one round to the next keeps its money; one that comes draws its own.</summary>
    [Fact]
    public void A_guest_keeps_its_money_while_it_stays_in_its_room()
    {
        var table = Table();
        var first = Round(11, XocDiaTuLinhRoom.HoangKimLong, T0);
        table.Begin(XocDiaTuLinhRoom.HoangKimLong, first, T0, []);
        table.Close(XocDiaTuLinhRoom.HoangKimLong, first.Id);
        table.Paid(XocDiaTuLinhRoom.HoangKimLong, first);
        var after = table.Guests(XocDiaTuLinhRoom.HoangKimLong).ToDictionary(guest => guest.Guest.PlayerId, guest => guest.Money);

        var next = Round(15, XocDiaTuLinhRoom.HoangKimLong, T0 + RoundLength);
        table.Begin(XocDiaTuLinhRoom.HoangKimLong, next, next.Times.Opens, []);

        var stayed = table.Guests(XocDiaTuLinhRoom.HoangKimLong).Where(guest => after.ContainsKey(guest.Guest.PlayerId)).ToList();
        Assert.NotEmpty(stayed);
        Assert.All(stayed, guest => Assert.Equal(after[guest.Guest.PlayerId], guest.Money));
        Assert.Contains(stayed, guest =>
            guest.Money != XocDiaTuLinhVirtualTable.CandidateMoney(guest.Guest.PlayerId) && guest.Money != XocDiaTuLinhVirtualTable.InitialMoney(XocDiaTuLinhRoom.HoangKimLong, guest.Guest.PlayerId));
    }

    /// <summary>
    /// Hoàng Kim Long's seats hold 100–200 million at any hour — its candidates are as many whatever the audience — and keep it,
    /// round after round: a seat's clicks never take it below 100 million, its wins never above 200.
    /// </summary>
    [Fact]
    public void Hoang_Kim_Longs_seats_hold_100_to_200_million_at_any_hour()
    {
        var short8 = 0;
        var rounds = 0;
        foreach (var start in new[] { XocDiaTuLinhGuestsTests.Peak, XocDiaTuLinhGuestsTests.Quiet })
        {
            var table = Table();
            for (var k = 0; k < 1200; k++)
            {
                var opened = BeginAll(table, start + (RoundLength * k), k);
                var seats = table.Guests(XocDiaTuLinhRoom.HoangKimLong).Take(XocDiaTuLinhVirtualTable.Seats).ToList();
                rounds++;
                short8 += seats.Count < XocDiaTuLinhVirtualTable.Seats || seats.Any(guest => guest.Money < 100_000_000) ? 1 : 0;
                SettleAll(table, opened);
                Assert.All(seats.Where(guest => guest.Money >= 100_000_000), guest =>
                    Assert.InRange(table.MoneyOf(XocDiaTuLinhRoom.HoangKimLong, guest.Guest.PlayerId) ?? 0, 100_000_000, 200_000_000));
            }
        }

        // Fewer than eight candidates at the opening — the richest standing guests fill the seats: rare (§3.1, ≤ ~4 %). Measured
        // ~4.8 % over 2,400 rounds; a bound of 6 % holds there by ~2.7 σ, where 240 rounds (σ ~1.4 %) held it by less than one.
        Assert.True(short8 <= rounds * 0.06, $"{short8} of {rounds} rounds had a seat below 100 million");
    }

    /// <summary>
    /// The seats change once or twice a round (owner, 2026-10-16: "đổi ghế như Sunwin" — Xóc Đĩa unmeasured, 1–2 a round), at
    /// Hoàng Kim Long by its candidates' stays, in a small room by its guests': a guest who comes into the eight or leaves it.
    /// </summary>
    [Theory]
    [InlineData(XocDiaTuLinhRoom.HoangKimLong)]
    [InlineData(XocDiaTuLinhRoom.HoaChuTuoc)]
    public void The_seats_change_once_or_twice_a_round_at_the_peak(XocDiaTuLinhRoom room)
    {
        var table = Table();
        HashSet<long>? last = null;
        var changes = new List<int>();
        for (var k = 0; k < 220; k++)
        {
            var opened = BeginAll(table, XocDiaTuLinhGuestsTests.Peak + (RoundLength * k), k);
            var seated = table.Guests(room).Take(XocDiaTuLinhVirtualTable.Seats).Select(guest => guest.Guest.PlayerId).ToHashSet();
            if (last is not null)
            {
                changes.Add(seated.Count(id => !last.Contains(id)));
            }

            last = seated;
            SettleAll(table, opened);
        }

        Assert.InRange(changes.Average(), 1.0, 2.0);
    }

    /// <summary>Round <paramref name="k"/> of the four rooms, opened together at <paramref name="opens"/>, each with coins of its own.</summary>
    private static List<(XocDiaTuLinhRoom Room, XocDiaRoundRecord Round)> BeginAll(XocDiaTuLinhVirtualTable table, DateTimeOffset opens, int k)
    {
        var opened = new List<(XocDiaTuLinhRoom, XocDiaRoundRecord)>();
        foreach (var room in XocDiaTuLinhOptions.AllRooms)
        {
            var white = ((k * 7) + (int)room) % 5;
            var round = Round((k * 4L) + (long)room + 1, room, opens, [.. Enumerable.Range(0, 4).Select(coin => coin < white ? CoinFace.White : CoinFace.Red)]);
            table.Begin(room, round, opens, []);
            opened.Add((room, round));
        }

        return opened;
    }

    /// <summary>The rounds' betting over and their guests paid on their own coins.</summary>
    private static void SettleAll(XocDiaTuLinhVirtualTable table, List<(XocDiaTuLinhRoom Room, XocDiaRoundRecord Round)> opened)
    {
        foreach (var (room, round) in opened)
        {
            table.Close(room, round.Id);
            table.Paid(room, round);
        }
    }

    private static readonly CrowdUses Uses = XocDiaTuLinhGuestsTests.UsesOf(3_000);

    private static XocDiaTuLinhVirtualTable Table(bool enabled = true)
    {
        var table = new XocDiaTuLinhVirtualTable(XocDiaTuLinhOptions.Production, enabled, Uses, XocDiaTuLinhGuestsTests.Calendar);
        table.Roster([.. XocDiaTuLinhGuestsTests.Identities(3_000).Select(name => new XocDiaCrowdName(name.Id, name.CreatedAt, $"name{name.Id}"))]);
        return table;
    }

    private static XocDiaRoundRecord Round(long id, XocDiaTuLinhRoom room, DateTimeOffset opens, params CoinFace[] faces)
    {
        var coins = faces.Length == 4 ? new Coins(faces[0], faces[1], faces[2], faces[3]) : new Coins(CoinFace.Red, CoinFace.White, CoinFace.Red, CoinFace.Red);
        return new XocDiaRoundRecord(
            id, (short)room, 1, XocDiaRoundStatus.Open, 1_000, RoundSchedule.Default.TimesFrom(opens), null, null, null, new RoundDraw(coins, new string('a', Commitment.KeyLength)));
    }
}
