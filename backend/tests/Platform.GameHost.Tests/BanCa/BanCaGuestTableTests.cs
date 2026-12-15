using System.Globalization;
using System.Text.Json.Nodes;
using Games.BanCa;
using Games.BanCa.ThiemThu;
using Microsoft.Extensions.Configuration;
using Platform.Core.Time;
using Platform.GameHost.Games.BanCa;
using Platform.GameHost.Games.BanCa.ThiemThu;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.BanCa;
using Platform.Infrastructure.Games.Crowd;
using Platform.Protocol.BanCa;

namespace Platform.GameHost.Tests.BanCa;

/// <summary>
/// Bắn Cá's guests (docs/THIET-KE-BAN-CA.md §12): crowd names at a desk's free seats while real players shoot there — one at a time,
/// as many as the hour wants, each name in one room only and in one place at a time; each plays as a person does: bursts at its pace
/// with rests between, aimed within the wire's angles at the fish it plays for, a boss or a parade's fish locked, never more than 20
/// bullets in the air, a catch only of the plain fish its bullet was fired at; its money in memory; a real player's seat sends the
/// guest there away first; nobody real left, every guest leaves; no line for game 400, none comes.
/// </summary>
public sealed class BanCaGuestTableTests
{
    /// <summary>Thiềm Thừ's rules (400): the fish, parades and worlds these tests draw.</summary>
    private static BanCaRules ThiemThu => BanCaThiemThuRules.Rules;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    /// <summary>21:30 in Hà Nội: the evening's peak, a full table.</summary>
    private static readonly DateTimeOffset Peak = new(2026, 11, 7, 14, 30, 0, TimeSpan.Zero);

    private static readonly RoomRules Rules = global::Games.BanCa.Rooms.Defaults[0];

    /// <summary>Thiềm Thừ's frames: the guests' avatars as Sunwin's bundle names them.</summary>
    private static readonly BanCaThiemThuWire Wire = new();

    [Fact]
    public void Guests_come_one_at_a_time_as_the_hour_wants_each_name_in_one_place_and_all_leave_when_nobody_is_left()
    {
        var crowd = Crowd(Uses(BanCaVersions.ThiemThuGameId), mostPerDesk: 3);
        var table = new BanCaGuestTable(crowd, new Random(1), Wire);
        var other = new BanCaGuestTable(crowd, new Random(2), Wire);

        // Seat 0 is a real player's. The first guest sits within 0.8–4 s, the others at least 4 s apart, up to the peak's 3.
        var arrivals = new List<(long At, JsonNode Guest)>();
        for (long hostNow = 0; hostNow <= 90_000; hostNow += 100)
        {
            var turn = table.Turn(hostNow, hostNow, Peak, peopleHere: true, new HashSet<short> { 0 }, Rules, ThiemThu, () => []);
            arrivals.AddRange(turn.Frames.Where(frame => Id(frame) == BanCaWire.GamePlayerEnter).Select(frame => (hostNow, frame["content"]!)));
        }

        Assert.Equal(3, arrivals.Count);
        // Turns come every 100 ms here: an arrival is due at most one turn late.
        Assert.InRange(arrivals[0].At, BanCaGuestTable.LeastFirstMs, BanCaGuestTable.MostFirstMs + 100);
        Assert.All(arrivals.Zip(arrivals.Skip(1)), pair => Assert.InRange(pair.Second.At - pair.First.At, BanCaGuestTable.LeastNextMs, BanCaGuestTable.MostNextMs + 100));
        Assert.Equal([1L, 2L, 3L], arrivals.Select(arrival => arrival.Guest["staId"]!.GetValue<long>()).Order());
        Assert.All(arrivals, arrival =>
        {
            var id = arrival.Guest["uid"]!.GetValue<long>();
            Assert.Equal(RoomKind.Normal, BanCaCrowd.RoomOf(id));
            Assert.Equal(BanCaCrowd.SeatMoney(id), arrival.Guest["wl"]!.GetValue<long>());
            Assert.Contains(arrival.Guest["bmul"]!.GetValue<long>(), Rules.Bets);
        });

        // Another desk of the room on this host never seats the same names.
        for (long hostNow = 0; hostNow <= 90_000; hostNow += 100)
        {
            other.Turn(hostNow, hostNow, Peak, peopleHere: true, new HashSet<short>(), Rules, ThiemThu, () => []);
        }

        Assert.NotEmpty(other.Guests);
        Assert.Empty(table.Guests.Select(guest => guest.Name.Id).Intersect(other.Guests.Select(guest => guest.Name.Id)));

        // Nobody real left: every guest leaves (2008), its name free for another desk.
        var left = table.Turn(90_100, 90_100, Peak, peopleHere: false, new HashSet<short>(), Rules, ThiemThu, () => []);
        Assert.Equal([1L, 2L, 3L], left.Frames.Where(frame => Id(frame) == BanCaWire.GameExit).Select(frame => frame["content"]!["staId"]!.GetValue<long>()).Order());
        Assert.Empty(table.Guests);
        Assert.NotNull(crowd.Take(Peak, RoomKind.Normal, new Random(3)));
    }

    [Fact]
    public void The_three_rooms_never_seat_the_same_people_and_a_room_shows_other_faces_on_a_return()
    {
        var crowd = Crowd(Uses(BanCaVersions.ThiemThuGameId), mostPerDesk: 3);
        var seen = new Dictionary<RoomKind, List<HashSet<long>>>();
        foreach (var room in new[] { RoomKind.Normal, RoomKind.Dragon, RoomKind.Frog })
        {
            var rules = Rules with { Kind = room };
            seen[room] = [];
            for (var visit = 0; visit < 6; visit++)
            {
                var table = new BanCaGuestTable(crowd, new Random((int)room * 100 + visit), Wire);
                for (long hostNow = 0; hostNow <= 90_000; hostNow += 500)
                {
                    table.Turn(hostNow, hostNow, Peak, peopleHere: true, new HashSet<short> { 0 }, rules, ThiemThu, () => []);
                }

                var names = table.Guests.Select(guest => guest.Name.Id).ToHashSet();
                Assert.NotEmpty(names);
                Assert.All(names, id => Assert.Equal(room, BanCaCrowd.RoomOf(id)));
                seen[room].Add(names);
                table.Turn(90_500, 90_500, Peak, peopleHere: false, new HashSet<short>(), rules, ThiemThu, () => []);
            }
        }

        // No name in two rooms; and coming back to a room does not always find the same faces.
        var everyRoom = seen.Values.Select(visits => visits.SelectMany(names => names).ToHashSet()).ToList();
        Assert.Empty(everyRoom[0].Intersect(everyRoom[1]));
        Assert.Empty(everyRoom[0].Intersect(everyRoom[2]));
        Assert.Empty(everyRoom[1].Intersect(everyRoom[2]));
        Assert.All(seen.Values, visits => Assert.Contains(visits.Skip(1), names => !names.SetEquals(visits[0])));

        // The deal itself: every room takes about a third of the names.
        var deal = Enumerable.Range(1, 30_000).GroupBy(id => BanCaCrowd.RoomOf(id)).ToDictionary(group => group.Key, group => group.Count());
        Assert.All(deal.Values, count => Assert.InRange(count, 9_000, 11_000));
    }

    [Theory]
    [InlineData(22, 1)] // 05:00 in Hà Nội: 0.28 of the peak, one guest
    [InlineData(6, 2)] // 13:00: 0.68, two
    [InlineData(14, 3)] // 21:00: the peak, three
    public void The_hour_sets_how_many_guests_a_desk_seats(int utcHour, int wanted)
    {
        var crowd = Crowd(Uses(BanCaVersions.ThiemThuGameId), mostPerDesk: 3);
        Assert.Equal(wanted, crowd.WantedAt(new DateTimeOffset(2026, 11, 7, utcHour, 0, 0, TimeSpan.Zero)));
        Assert.Equal(1, Crowd(Uses(BanCaVersions.ThiemThuGameId), mostPerDesk: 1).WantedAt(Peak));
    }

    [Theory]
    [InlineData(0, 380, 600, 90)] // straight above seat 0's gun
    [InlineData(1, 1428, 600, 45)] // up and to the right of seat 1's gun
    [InlineData(2, 900, 100, 90)] // straight below seat 2's gun: up in its own, turned frame
    [InlineData(3, 380, 100, 90)]
    [InlineData(2, 1428, 120, 135)] // seat 2: to the world's right is to its own left
    [InlineData(0, 100, 40, 180)] // below seat 0's horizon, to the left: flat along it
    [InlineData(0, 900, 40, 0)] // below it, to the right
    public void A_shot_is_aimed_from_its_seats_gun_in_the_seats_own_frame_within_the_wires_angles(short seat, double x, double y, double degrees)
    {
        Assert.Equal(degrees, BanCaAim.AngleTo(seat, new PathPoint(x, y)), 0.5);
        Assert.Equal((long)Math.Ceiling(528 / BanCaAim.BulletSpeed * 1000), BanCaAim.FlightMs(0, new PathPoint(380, 600)));
    }

    [Fact]
    public void A_guest_plays_in_bursts_at_its_pace_aimed_and_locked_never_more_than_20_in_the_air_and_catches_only_the_plain_fish_it_fired_at()
    {
        var crowd = Crowd(Uses(BanCaVersions.ThiemThuGameId), mostPerDesk: 3);
        var table = new BanCaGuestTable(crowd, new Random(4), Wire);
        var plain = ThiemThu.Kinds.Where(kind => SpecialFish.Blastable(ThiemThu, kind.Kind)).Select(kind => kind.Kind).Take(4).ToList();

        // A sea that never empties: plain fish crossing from left to right (paths the server knows), a bomb fish, a parade's fish
        // and the dragon (only the client places those two).
        var dead = new HashSet<long>();
        List<BanCaGuestTarget> Sight(long worldNow)
        {
            var sight = new List<BanCaGuestTarget>();
            for (var id = 1L; id <= 3_000 && sight.Count < 25; id++)
            {
                if (dead.Contains(id))
                {
                    continue;
                }

                var y = 150 + (id % 5 * 90);
                var start = (id % 7) * 1_000;
                sight.Add(new BanCaGuestTarget(id, plain[(int)(id % plain.Count)], 2 + (int)(id % 10), true, ms => new PathPoint(100 + ((ms - start) % 30_000 / 30.0), y)));
            }

            sight.Add(new BanCaGuestTarget(9_001, FishKinds.BombFish, SpecialFish.BombWorth, false, ms => new PathPoint(640, 500)));
            sight.Add(new BanCaGuestTarget(9_002, plain[0], 5, true, static _ => null));
            sight.Add(new BanCaGuestTarget(9_003, FishKinds.Dragon, 300, false, static _ => null));
            return sight;
        }

        var frames = new List<(long At, JsonObject Frame)>();
        var mostInFlight = 0;
        for (long hostNow = 0; hostNow <= 180_000; hostNow += 100)
        {
            var worldNow = hostNow;
            var turn = table.Turn(hostNow, worldNow, Peak, peopleHere: true, new HashSet<short> { 0 }, Rules, ThiemThu, () => Sight(worldNow));
            Assert.All(turn.Killed, id => Assert.True(dead.Add(id)));
            frames.AddRange(turn.Frames.Select(frame => (hostNow, frame)));
            mostInFlight = Math.Max(mostInFlight, table.Guests.Count == 0 ? 0 : table.Guests.Max(guest => guest.InFlight));
        }

        Assert.Equal(3, table.Guests.Count);
        Assert.InRange(mostInFlight, 1, BanCaGuest.MostInFlight);
        foreach (var guest in table.Guests)
        {
            var mine = frames.Where(f => Id(f.Frame) != BanCaWire.GamePlayerEnter && f.Frame["content"]!["staId"]!.GetValue<long>() == guest.Seat).ToList();
            var shots = mine.Where(f => Id(f.Frame) == BanCaWire.GameFire).Select(f => (f.At, Shot: f.Frame["content"]!)).ToList();
            var catches = mine.Where(f => Id(f.Frame) == BanCaWire.GameCatchFish).Select(f => f.Frame["content"]!).ToList();

            // Every angle within the wire's [0, 180]; every level one of the room's; bullet ids one after another.
            Assert.All(shots, shot => Assert.InRange(shot.Shot["ag"]!.GetValue<double>(), 0, 180));
            Assert.All(shots, shot => Assert.Contains(shot.Shot["bmul"]!.GetValue<long>(), Rules.Bets));
            Assert.Equal(shots.Select(shot => shot.Shot["bid"]!.GetValue<long>()).Order(), shots.Select(shot => shot.Shot["bid"]!.GetValue<long>()));

            // A person's pace: several shots a second in a burst, rests between, never faster than its auto-fire.
            var gaps = shots.Zip(shots.Skip(1), (a, b) => b.At - a.At).ToList();
            Assert.InRange(shots.Count / 180.0, 1.0, 7.0);
            Assert.True(gaps.Count(gap => gap <= 300) > gaps.Count / 2, "most shots come in bursts");
            Assert.Contains(gaps, gap => gap >= guest.Style.PauseLeastMs);

            // Locks: the fish only the client places, and only those or a fish it plays for.
            var locked = shots.Where(shot => shot.Shot["lfid"]!.GetValue<long>() != -1).Select(shot => shot.Shot["lfid"]!.GetValue<long>()).ToList();
            Assert.All(locked, fishId => Assert.True(fishId is (>= 1 and <= 3_000) or 9_001 or 9_002 or 9_003));

            // Catches: plain fish it fired at only (never the bomb, never the dragon), each once, at its kind's multiples of the
            // bullet's own level.
            Assert.NotEmpty(catches);
            Assert.All(catches, caught =>
            {
                var id = caught["fid"]!.GetValue<long>();
                Assert.DoesNotContain(id, new long[] { 9_001, 9_003 });
                var kind = id == 9_002 ? plain[0] : plain[(int)(id % plain.Count)];
                var bet = caught["bmul"]!.GetValue<long>();
                Assert.Contains(bet, Rules.Bets);
                Assert.Contains(caught["grw"]!.GetValue<long>() / bet, ThiemThu.KindOf(kind).MultiplierValues.Select(value => (long)value));
            });

            // The money as the shots and catches say, every 2007 and 2037 telling it as it was then.
            var money = guest.Name.Money;
            foreach (var (_, frame) in mine)
            {
                var content = frame["content"]!;
                switch (Id(frame))
                {
                    case BanCaWire.GameFire:
                        money -= content["bmul"]!.GetValue<long>();
                        break;
                    case BanCaWire.GameCatchFish:
                        money += content["grw"]!.GetValue<long>();
                        Assert.Equal(money, content["wl"]!.GetValue<long>());
                        break;
                    case BanCaWire.GameWallet:
                        Assert.Equal(money, content["wl"]!.GetValue<long>());
                        break;
                }
            }

            Assert.Equal(money, guest.Money);
        }

        Assert.Equal(frames.Count(f => Id(f.Frame) == BanCaWire.GameCatchFish), dead.Count);
    }

    [Fact]
    public void A_real_player_sitting_sends_the_guest_at_that_seat_away_first_and_no_guest_sits_at_a_players_seat()
    {
        var crowd = Crowd(Uses(BanCaVersions.ThiemThuGameId), mostPerDesk: 3);
        var table = new BanCaGuestTable(crowd, new Random(3), Wire);
        for (long hostNow = 0; hostNow <= 90_000; hostNow += 100)
        {
            table.Turn(hostNow, hostNow, Peak, peopleHere: true, new HashSet<short> { 3 }, Rules, ThiemThu, () => []);
        }

        Assert.Equal([0, 1, 2], table.Guests.Select(guest => (int)guest.Seat).Order());
        var gone = table.Vacate(1);
        Assert.Equal((BanCaWire.GameExit, 1L), (Id(gone!), gone!["content"]!["staId"]!.GetValue<long>()));
        Assert.Null(table.Vacate(1));

        // The player holds seats 1 and 3 now: the guests stay at 0 and 2, none comes to 1.
        for (long hostNow = 90_100; hostNow <= 150_000; hostNow += 100)
        {
            var turn = table.Turn(hostNow, hostNow, Peak, peopleHere: true, new HashSet<short> { 1, 3 }, Rules, ThiemThu, () => []);
            Assert.DoesNotContain(turn.Frames, frame => Id(frame) == BanCaWire.GamePlayerEnter);
        }

        Assert.Equal([0, 2], table.Guests.Select(guest => (int)guest.Seat).Order());
    }

    [Fact]
    public void A_guest_short_of_a_bullet_stops_shooting_and_leaves()
    {
        var bets = new long[] { 600, 1_200 };
        var guest = new BanCaGuest(new BanCaGuestName(7, "seven", 1_000), 2, bets, 0, new Random(5));
        var sight = new List<BanCaGuestTarget> { new(1, ThiemThu.Kinds.First(kind => SpecialFish.Blastable(ThiemThu, kind.Kind)).Kind, 2, true, static _ => new PathPoint(640, 360)) };
        var shot = Enumerable.Range(0, 200).Select(step => guest.Act(step * 100, step * 100, sight, bets)).FirstOrDefault(shot => shot is not null);
        Assert.NotNull(shot);
        Assert.Equal(600, shot!.Bet);
        Assert.Equal(400, guest.Money);
        Assert.True(guest.Broke(bets));
        Assert.All(Enumerable.Range(200, 100), step => Assert.Null(guest.Act(step * 100, step * 100, sight, bets)));
        guest.Won(1_200, 600);
        Assert.False(guest.Broke(bets));
    }

    [Fact]
    public void No_guest_comes_without_the_crowds_line_for_the_game_or_while_switched_off()
    {
        var elsewhere = Crowd(Uses(420), mostPerDesk: 2);
        Assert.False(elsewhere.Enabled);
        Assert.Empty(new BanCaGuestTable(elsewhere, new Random(6), Wire).Turn(10_000, 10_000, Peak, peopleHere: true, new HashSet<short>(), Rules, ThiemThu, () => []).Frames);

        var off = new BanCaCrowd(new BanCaVersion(BanCaVersions.ThiemThuGameId), BanCaBotOptions.Off, Uses(BanCaVersions.ThiemThuGameId), Calendar);
        off.Know(Names(40));
        Assert.False(off.Enabled);
        Assert.Null(off.Take(Peak, RoomKind.Normal, new Random(7)));
        Assert.Empty(new BanCaGuestTable(off, new Random(7), Wire).Turn(10_000, 10_000, Peak, peopleHere: true, new HashSet<short>(), Rules, ThiemThu, () => []).Frames);
    }

    /// <summary>The admin's switch (V349) within the configuration: fewer a desk sends the extra guests away one a turn; off, every guest.</summary>
    [Fact]
    public void The_admins_switch_seats_fewer_guests_or_none_within_the_configuration()
    {
        var crowd = Crowd(Uses(BanCaVersions.ThiemThuGameId), mostPerDesk: 3);
        var table = new BanCaGuestTable(crowd, new Random(8), Wire);
        long hostNow = 0;
        for (; hostNow <= 90_000; hostNow += 100)
        {
            table.Turn(hostNow, hostNow, Peak, peopleHere: true, new HashSet<short> { 0 }, Rules, ThiemThu, () => []);
        }

        Assert.Equal(3, table.Guests.Count);

        // A count above the configuration's does not raise it.
        Assert.Equal(2, Crowd(Uses(BanCaVersions.ThiemThuGameId), mostPerDesk: 2).MostPerDesk);
        var capped = Crowd(Uses(BanCaVersions.ThiemThuGameId), mostPerDesk: 2);
        capped.Set(new BanCaBotSettings(true, 3));
        Assert.Equal(2, capped.MostPerDesk);

        // One a desk: two leave, one a turn.
        crowd.Set(new BanCaBotSettings(true, 1));
        var first = table.Turn(hostNow, hostNow, Peak, peopleHere: true, new HashSet<short> { 0 }, Rules, ThiemThu, () => []);
        Assert.Single(first.Frames, frame => Id(frame) == BanCaWire.GameExit);
        hostNow += 100;
        table.Turn(hostNow, hostNow, Peak, peopleHere: true, new HashSet<short> { 0 }, Rules, ThiemThu, () => []);
        Assert.Single(table.Guests);

        // Off: the last one leaves, and none comes back.
        crowd.Set(new BanCaBotSettings(false, 1));
        Assert.False(crowd.Enabled);
        for (hostNow += 100; hostNow <= 200_000; hostNow += 100)
        {
            Assert.DoesNotContain(table.Turn(hostNow, hostNow, Peak, peopleHere: true, new HashSet<short> { 0 }, Rules, ThiemThu, () => []).Frames, frame => Id(frame) == BanCaWire.GamePlayerEnter);
        }

        Assert.Empty(table.Guests);
    }

    [Fact]
    public void A_guests_money_is_even_in_the_logarithm_over_the_seat_band_in_whole_thousands_and_its_style_is_its_own()
    {
        var money = Enumerable.Range(1, 10_000).Select(id => BanCaCrowd.SeatMoney(id)).ToList();
        Assert.All(money, value => Assert.InRange(value, BotSeats.MinSeatMoney, BotSeats.MaxSeatMoney));
        Assert.All(money, value => Assert.Equal(0, value % 1_000));
        Assert.InRange(money.Order().ElementAt(money.Count / 2), 55_000_000, 72_000_000);
        Assert.Equal(money, Enumerable.Range(1, 10_000).Select(id => BanCaCrowd.SeatMoney(id)));

        // A name plays the same way every time; the crowd plays many ways, most at the lowest levels.
        var styles = Enumerable.Range(1, 2_000).Select(id => BanCaGuestStyle.Of(id)).ToList();
        Assert.Equal(styles, Enumerable.Range(1, 2_000).Select(id => BanCaGuestStyle.Of(id)));
        Assert.Equal([150, 250], styles.Select(style => style.GapMs).Distinct().Order());
        Assert.InRange(styles.Count(style => style.BetPlace <= 1), 1_400, 1_650);
        Assert.All(styles, style => Assert.True(style.BurstLeastMs < style.BurstMostMs && style.PauseLeastMs < style.PauseMostMs));
    }

    private static long Id(JsonObject frame) => frame["requestId"]!.GetValue<long>();

    private static BanCaCrowd Crowd(CrowdUses uses, int mostPerDesk)
    {
        var crowd = new BanCaCrowd(new BanCaVersion(BanCaVersions.ThiemThuGameId), new BanCaBotOptions(true, mostPerDesk), uses, Calendar);
        crowd.Know(Names(60));
        return crowd;
    }

    private static List<(CrowdIdentity Identity, string Name)> Names(int count) =>
        [.. Enumerable.Range(1, count).Select(i => (new CrowdIdentity(500 + i, DateTimeOffset.UnixEpoch), "name" + i.ToString(CultureInfo.InvariantCulture)))];

    private static CrowdUses Uses(long gameId) => CrowdUses.From(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = "60",
            [$"{CrowdUses.UsesKey}:{gameId}:Seats:Size"] = "36",
            [$"{CrowdUses.UsesKey}:{gameId}:Seats:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        })
        .Build());
}
