using System.Globalization;
using Microsoft.Extensions.Configuration;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.XocDia;
using Platform.GameHost.Games.XocDia.TuLinh;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.XocDia;

namespace Platform.GameHost.Tests;

/// <summary>
/// Which crowd names are guests of which Tứ Linh room (<see cref="XocDiaTuLinhGuests"/>, docs/THIET-KE-BOT-CHUNG.md §2.1, §3.1): the
/// names <see cref="CrowdNames"/> holds for game 14 — its seats the rooms' seat names, as many at any hour: Hoàng Kim Long's
/// candidates and each small room's regulars; its guests the four rooms' standing guests, as many as the room is full — each in
/// one room for its stay.
/// </summary>
public sealed class XocDiaTuLinhGuestsTests
{
    /// <summary>21:00 in Vietnam: the evening peak.</summary>
    public static readonly DateTimeOffset Peak = new(2026, 10, 15, 14, 0, 0, TimeSpan.Zero);

    /// <summary>05:00 in Vietnam: the quietest hour.</summary>
    public static readonly DateTimeOffset Quiet = new(2026, 10, 15, 22, 0, 0, TimeSpan.Zero);

    public static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static readonly TimeSpan RoundLength = TimeSpan.FromSeconds(33);
    private static readonly IReadOnlyList<CrowdIdentity> Names = Identities(3_000);
    private static readonly CrowdUses Uses = UsesOf(3_000);

    [Fact]
    public void Every_guest_is_a_name_game_14_holds_and_of_one_room()
    {
        for (var round = 0; round < 200; round++)
        {
            var opens = Peak + (RoundLength * round);
            var rooms = XocDiaTuLinhGuests.At(opens, Names, Uses, Calendar);
            List<long> all = [.. rooms.Values.SelectMany(room => room.Candidates.Concat(room.Standing))];

            Assert.Equal(all.Count, all.Distinct().Count());
            Assert.All(rooms.Values.SelectMany(room => room.Candidates), id => Assert.Equal<(long, CrowdUseKind)?>((14, CrowdUseKind.Seats), CrowdNames.HeldBy(id, opens, Uses, Calendar)));
            Assert.All(rooms.Values.SelectMany(room => room.Standing), id => Assert.Equal<(long, CrowdUseKind)?>((14, CrowdUseKind.Guests), CrowdNames.HeldBy(id, opens, Uses, Calendar)));
        }
    }

    /// <summary>
    /// The rooms' seat names are as many at any hour — Hoàng Kim Long's candidates keep its seats' band when the room is quiet, a
    /// small room's regulars its eight seats full — while the standing guests follow the audience's day.
    /// </summary>
    [Fact]
    public void The_rooms_seat_names_are_as_many_at_any_hour_and_the_standing_guests_follow_the_audience()
    {
        // Within the hour around each: two hundred openings a stint apart, the names drawn again at each.
        IEnumerable<DateTimeOffset> Around(DateTimeOffset at) =>
            Enumerable.Range(0, 200).Select(round => at.AddMinutes(-30) + TimeSpan.FromSeconds(round * 9.0));
        double Mean(DateTimeOffset at, Func<IReadOnlyDictionary<XocDiaTuLinhRoom, XocDiaRoomGuests>, int> count) =>
            Around(at).Average(opens => count(XocDiaTuLinhGuests.At(opens, Names, Uses, Calendar)));
        double Expected(DateTimeOffset at) => Around(at).Average(opens => 91 * BotAudience.Fullness(14, opens, Calendar.TimeZone));

        // The seat names over a whole day, 43 s apart — a stay lasts five minutes, so an hour's are too few to average — and
        // as many in its quietest hours as in its fullest.
        List<IReadOnlyDictionary<XocDiaTuLinhRoom, XocDiaRoomGuests>> day = [.. Enumerable.Range(0, 2_000).Select(round => XocDiaTuLinhGuests.At(Quiet + TimeSpan.FromSeconds(round * 43.0), Names, Uses, Calendar))];
        double DayMean(XocDiaTuLinhRoom room, Func<DateTimeOffset, bool> when) =>
            day.Where((_, round) => when(Quiet + TimeSpan.FromSeconds(round * 43.0))).Average(rooms => rooms[room].Candidates.Count);
        Func<DateTimeOffset, bool> always = _ => true;
        Func<DateTimeOffset, bool> quieter = at => BotAudience.Fullness(14, at, Calendar.TimeZone) < 0.5;
        Assert.InRange(DayMean(XocDiaTuLinhRoom.HoangKimLong, always), 12.5, 15.5);
        Assert.All(
            [XocDiaTuLinhRoom.HoaChuTuoc, XocDiaTuLinhRoom.HaiHuyenVu, XocDiaTuLinhRoom.PhongBachHo],
            room => Assert.InRange(DayMean(room, always), 18, 21.5));
        Assert.All(XocDiaTuLinhOptions.AllRooms, room => Assert.InRange(DayMean(room, quieter) / DayMean(room, always), 0.85, 1.15));

        int Standing(IReadOnlyDictionary<XocDiaTuLinhRoom, XocDiaRoomGuests> rooms) => rooms.Values.Sum(room => room.Standing.Count);
        Assert.InRange(Mean(Peak, Standing), Expected(Peak) * 0.85, Expected(Peak) * 1.15);
        Assert.InRange(Mean(Quiet, Standing), Expected(Quiet) * 0.75, Expected(Quiet) * 1.25);
        Assert.True(Mean(Peak, Standing) > 2 * Mean(Quiet, Standing), "the standing guests follow the audience's day");
    }

    /// <summary>
    /// Eight seats full at any hour (owner, 2026-10-16: "ghế không được trống"): at the quietest hour, a small room — its standing
    /// guests some four — holds eight guests or more in all but a few rounds in a hundred thousand, its regulars there whatever
    /// the audience; Hoàng Kim Long, with its candidates and its standing guests, too.
    /// </summary>
    [Fact]
    public void Every_room_holds_eight_guests_at_the_quietest_hour()
    {
        var rounds = 0;
        var short8 = XocDiaTuLinhOptions.AllRooms.ToDictionary(room => room, _ => 0);
        var fewest = XocDiaTuLinhOptions.AllRooms.ToDictionary(room => room, _ => int.MaxValue);
        // Two hours about 05:00 in Vietnam, a round's length apart.
        for (var opens = Quiet.AddHours(-1); opens < Quiet.AddHours(1); opens += RoundLength)
        {
            rounds++;
            foreach (var (room, guests) in XocDiaTuLinhGuests.At(opens, Names, Uses, Calendar))
            {
                var count = guests.Candidates.Count + guests.Standing.Count;
                short8[room] += count < 8 ? 1 : 0;
                fewest[room] = Math.Min(fewest[room], count);
            }
        }

        Assert.True(rounds > 200, $"{rounds} rounds");
        Assert.All(XocDiaTuLinhOptions.AllRooms, room => Assert.True(short8[room] == 0, $"{room}: {short8[room]} of {rounds} rounds had fewer than eight guests (fewest {fewest[room]})"));
    }

    /// <summary>The seat names share the rooms as set: Hoàng Kim Long its 14 candidates, each other room its 20 regulars.</summary>
    [Fact]
    public void The_rooms_share_the_seat_names_as_set()
    {
        var byRoom = XocDiaTuLinhOptions.AllRooms.ToDictionary(room => room, _ => 0);
        for (var round = 0; round < 300; round++)
        {
            foreach (var (room, guests) in XocDiaTuLinhGuests.At(Quiet + (RoundLength * round * 10), Names, Uses, Calendar))
            {
                byRoom[room] += guests.Candidates.Count;
            }
        }

        var total = (double)byRoom.Values.Sum();
        Assert.Equal(74, XocDiaTuLinhVirtualShape.SeatNames);
        Assert.InRange(byRoom[XocDiaTuLinhRoom.HoangKimLong] / total, 14 / 74.0 - 0.03, 14 / 74.0 + 0.03);
        Assert.All([XocDiaTuLinhRoom.HoaChuTuoc, XocDiaTuLinhRoom.HaiHuyenVu, XocDiaTuLinhRoom.PhongBachHo], room => Assert.InRange(byRoom[room] / total, 20 / 74.0 - 0.03, 20 / 74.0 + 0.03));
    }

    /// <summary>The standing guests share the rooms as set: Hoàng Kim Long its 60 less its 14 candidates, each other room its 35 less its 20 regulars.</summary>
    [Fact]
    public void The_rooms_share_the_standing_guests_as_set()
    {
        var byRoom = XocDiaTuLinhOptions.AllRooms.ToDictionary(room => room, _ => 0);
        for (var round = 0; round < 300; round++)
        {
            foreach (var (room, guests) in XocDiaTuLinhGuests.At(Peak + (RoundLength * round * 10), Names, Uses, Calendar))
            {
                byRoom[room] += guests.Standing.Count;
            }
        }

        var total = (double)byRoom.Values.Sum();
        Assert.InRange(byRoom[XocDiaTuLinhRoom.HoangKimLong] / total, 46 / 91.0 - 0.04, 46 / 91.0 + 0.04);
        Assert.All([XocDiaTuLinhRoom.HoaChuTuoc, XocDiaTuLinhRoom.HaiHuyenVu, XocDiaTuLinhRoom.PhongBachHo], room => Assert.InRange(byRoom[room] / total, 15 / 91.0 - 0.03, 15 / 91.0 + 0.03));
    }

    /// <summary>A standing guest stays in its room through its stay, whichever round asks.</summary>
    [Fact]
    public void A_guest_keeps_its_room_through_its_stay()
    {
        var moved = 0;
        var kept = 0;
        for (var round = 0; round < 200; round++)
        {
            var opens = Peak + (RoundLength * round);
            var now = Placed(XocDiaTuLinhGuests.At(opens, Names, Uses, Calendar));
            var next = Placed(XocDiaTuLinhGuests.At(opens + RoundLength, Names, Uses, Calendar));
            foreach (var (id, room) in now)
            {
                if (next.TryGetValue(id, out var then) && CrowdNames.Stay(id, opens, Uses, Calendar) == CrowdNames.Stay(id, opens + RoundLength, Uses, Calendar))
                {
                    kept++;
                    moved += then == room ? 0 : 1;
                }
            }
        }

        Assert.True(kept > 1_000, $"{kept} guests seen twice in one stay");
        Assert.Equal(0, moved);
    }

    /// <summary>
    /// Game 14's names, as production sizes them (deploy/compose.yml, Crowd__Uses__14__*): 74 seat names of 5-minute stays — Hoàng
    /// Kim Long's 14 candidates and 20 regulars in each small room — and 91 standing guests at the peak of 4-minute stays —
    /// measured to change the seats 1–2 times a round with fewer than eight candidates at Hoàng Kim Long in ≤ 3 % of the rounds —
    /// and 120 racers a day, out of a crowd of <paramref name="reserve"/> names.
    /// </summary>
    internal static CrowdUses UsesOf(int reserve) => CrowdUses.From(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = reserve.ToString(CultureInfo.InvariantCulture),
            ["Crowd:Uses:14:Seats:Size"] = "74",
            ["Crowd:Uses:14:Seats:StayMinutes"] = "5",
            ["Crowd:Uses:14:Guests:Size"] = "91",
            ["Crowd:Uses:14:Guests:StayMinutes"] = "4",
            ["Crowd:Uses:14:Racers:Size"] = "120",
        })
        .Build());

    public static IReadOnlyList<CrowdIdentity> Identities(int count) => [.. Enumerable.Range(1, count).Select(id => new CrowdIdentity(id, Peak.AddDays(-1)))];

    private static Dictionary<long, XocDiaTuLinhRoom> Placed(IReadOnlyDictionary<XocDiaTuLinhRoom, XocDiaRoomGuests> rooms) =>
        rooms.SelectMany(room => room.Value.Standing.Select(id => (id, room.Key))).ToDictionary(pair => pair.id, pair => pair.Key);
}
