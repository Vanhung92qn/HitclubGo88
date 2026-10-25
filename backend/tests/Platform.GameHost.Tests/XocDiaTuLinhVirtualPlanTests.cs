using Games.XocDia;
using Platform.GameHost.Games.XocDia;
using Platform.GameHost.Games.XocDia.TuLinh;
using Platform.Infrastructure.Games.XocDia;
using Platform.Protocol.XocDia.TuLinh;

namespace Platform.GameHost.Tests;

/// <summary>
/// The virtual table's rounds, drawn as pure functions (docs/THIET-KE-XOC-DIA.md §4.12): the same round the same on every host;
/// the crowd on every gate the room shows, with the owner's money of the room on the Sicbo live table's ramp; the seated guests
/// clicking chips on their side of Chẵn and Lẻ within their money, never below the room's seats. Who the guests are:
/// XocDiaTuLinhGuestsTests.
/// </summary>
public sealed class XocDiaTuLinhVirtualPlanTests
{
    private static readonly TimeSpan Window = RoundSchedule.Default.Betting;
    private static readonly TimeSpan Frame = XocDiaTuLinhNarrator.BettingEvery;

    [Fact]
    public void A_round_is_drawn_the_same_on_every_host()
    {
        var guests = Guests(30);
        var one = Draw(1_234, XocDiaTuLinhRoom.HoaChuTuoc, guests, 1.0);
        var other = Draw(1_234, XocDiaTuLinhRoom.HoaChuTuoc, guests, 1.0);

        Assert.Equal(one.Guests, other.Guests);
        Assert.Equal(one.Frames.Count, other.Frames.Count);
        for (var k = 0; k < one.Frames.Count; k++)
        {
            Assert.Equal(one.Frames[k].Crowd, other.Frames[k].Crowd);
            Assert.Equal(one.Frames[k].Guests, other.Frames[k].Guests);
        }

        Assert.NotEqual(Crowd(one), Crowd(Draw(1_235, XocDiaTuLinhRoom.HoaChuTuoc, guests, 1.0)));
    }

    /// <summary>Hoàng Kim Long and Phong Bạch Hổ show six gates — no Sấp Đôi — the two MD5 rooms seven: the crowd bets those.</summary>
    [Theory]
    [InlineData(XocDiaTuLinhRoom.HoangKimLong, 6)]
    [InlineData(XocDiaTuLinhRoom.HoaChuTuoc, 7)]
    [InlineData(XocDiaTuLinhRoom.HaiHuyenVu, 7)]
    [InlineData(XocDiaTuLinhRoom.PhongBachHo, 6)]
    public void The_crowd_bets_every_gate_the_room_shows_and_no_other(XocDiaTuLinhRoom room, int gates)
    {
        for (long round = 1; round <= 50; round++)
        {
            var crowd = Crowd(Draw(round, room, Guests(10), 1.0));
            Assert.Equal(gates, crowd.Count);
            Assert.All(crowd.Keys, eid => Assert.True(XocDiaTuLinhOptions.Production.Of(room).Shows(eid)));
        }
    }

    /// <summary>
    /// At the peak the crowd brings each room the owner's money (2026-10-15): Hoàng Kim Long's Chẵn and Lẻ 100–200 million a gate,
    /// its other gates tens of millions to 100 million; a small room's Chẵn and Lẻ 5–30 million, its other gates 0.5–5 million.
    /// </summary>
    [Theory]
    [InlineData(XocDiaTuLinhRoom.HoangKimLong, 100_000_000, 200_000_000, 20_000_000, 100_000_000)]
    [InlineData(XocDiaTuLinhRoom.HoaChuTuoc, 5_000_000, 30_000_000, 500_000, 5_000_000)]
    [InlineData(XocDiaTuLinhRoom.PhongBachHo, 5_000_000, 30_000_000, 500_000, 5_000_000)]
    public void The_crowd_brings_each_room_the_owners_money_at_the_peak(XocDiaTuLinhRoom room, long evenOddLow, long evenOddHigh, long sideLow, long sideHigh)
    {
        var evenOdd = new List<long>();
        var side = new List<long>();
        for (long round = 1; round <= 400; round++)
        {
            foreach (var (eid, money) in Crowd(Draw(round, room, Guests(10), 1.0)))
            {
                (XocDiaTuLinhVirtualShape.FamilyOf(eid) == XocDiaGateFamily.EvenOdd ? evenOdd : side).Add(money);
            }
        }

        // Most rounds within the owner's band, the medians well inside it.
        Assert.InRange(Median(evenOdd), evenOddLow * 1.1, evenOddHigh * 0.9);
        Assert.InRange(Median(side), sideLow * 1.1, sideHigh * 0.9);
        Assert.InRange(evenOdd.Count(money => money >= evenOddLow && money <= evenOddHigh) / (double)evenOdd.Count, 0.6, 1.0);
        Assert.InRange(side.Count(money => money >= sideLow && money <= sideHigh) / (double)side.Count, 0.6, 1.0);
    }

    /// <summary>The crowd's money comes in on the live ramp: about two fifths of it by half the betting time.</summary>
    [Fact]
    public void The_crowd_money_comes_in_on_the_live_ramp()
    {
        var shares = new List<double>();
        for (long round = 1; round <= 200; round++)
        {
            var plan = Draw(round, XocDiaTuLinhRoom.HoangKimLong, Guests(10), 1.0);
            var half = plan.Frames.Take(plan.Frames.Count / 2).Sum(frame => frame.Crowd.Values.Sum());
            shares.Add((double)half / plan.Frames.Sum(frame => frame.Crowd.Values.Sum()));
        }

        Assert.InRange(shares.Average(), 0.30, 0.50);
    }

    /// <summary>
    /// Hoàng Kim Long's crowd flies on Chẵn and Lẻ about as often as the live table on Tài and Xỉu, at two thirds of its rate —
    /// some 30 flights a gate in 20 s at the peak — a small room a quarter as often; fewer when the room is less full.
    /// </summary>
    [Fact]
    public void Hoang_Kim_Long_flies_about_as_often_as_the_live_table_and_a_small_room_a_quarter_as_often()
    {
        static double Flights(XocDiaTuLinhRoom room, double fullness) => Enumerable.Range(1, 200)
            .Average(round => Draw(round, room, Guests(10), fullness).Frames.Count(frame => frame.Crowd.ContainsKey((int)Gate.Even)));

        Assert.InRange(Flights(XocDiaTuLinhRoom.HoangKimLong, 1.0), 24, 36);
        Assert.InRange(Flights(XocDiaTuLinhRoom.HaiHuyenVu, 1.0), 5, 11);
        Assert.InRange(Flights(XocDiaTuLinhRoom.HoangKimLong, 0.3), 6, 13);
    }

    /// <summary>
    /// The seated guests — the richest, as many as the seats they take — click a chip at a time (the client flies one), on one
    /// side of Chẵn and Lẻ in a round and on the room's gates only, never past their money down to the richest left standing, nor
    /// below the room's seats (Hoàng Kim Long's 100 million): there, its fourteen candidates and six standing guests.
    /// </summary>
    [Fact]
    public void A_seated_guest_clicks_chips_on_its_side_of_Chan_and_Le_within_its_money()
    {
        var guests = Guests(20);
        var money = guests.ToDictionary(
            guest => guest.PlayerId,
            guest => guest.PlayerId <= 14 ? XocDiaTuLinhVirtualTable.CandidateMoney(guest.PlayerId) : XocDiaTuLinhVirtualTable.InitialMoney(XocDiaTuLinhRoom.HoangKimLong, guest.PlayerId));
        var clicked = 0;
        for (long round = 1; round <= 200; round++)
        {
            var plan = XocDiaTuLinhVirtualPlan.ForRound(
                round, XocDiaTuLinhRoom.HoangKimLong, XocDiaTuLinhOptions.Production.Of(XocDiaTuLinhRoom.HoangKimLong), Window, Frame, guests, 1.0, 8, 0, id => money[id]);
            var seated = plan.Guests.Take(8).Select(guest => guest.PlayerId).ToHashSet();
            var floor = Math.Max(XocDiaTuLinhVirtualShape.Of(XocDiaTuLinhRoom.HoangKimLong).SeatLeastMoney, money[plan.Guests[8].PlayerId]);
            Assert.True(floor >= 100_000_000, $"the seats' floor is {floor}");
            var clicks = plan.Frames.SelectMany(frame => frame.Guests).ToList();
            clicked += clicks.Count;
            Assert.All(clicks, click =>
            {
                Assert.Contains(click.PlayerId, seated);
                Assert.Contains(click.Amount, XocDiaTuLinhWire.Chips);
                Assert.NotEqual((int)Gate.DoublePair, click.GateId);
            });
            foreach (var guest in clicks.GroupBy(click => click.PlayerId))
            {
                Assert.False(guest.Any(click => click.GateId == (int)Gate.Even) && guest.Any(click => click.GateId == (int)Gate.Odd));
                Assert.True(money[guest.Key] - guest.Sum(click => click.Amount) >= floor);
            }

            // Numbered in the order told, each once.
            Assert.Equal(Enumerable.Range(1, clicks.Count).Select(id => (long)id), clicks.Select(click => click.BetId));
        }

        Assert.True(clicked > 200 * 8, $"The seats clicked {clicked} times in 200 rounds.");
    }

    private static XocDiaVirtualRound Draw(long roundId, XocDiaTuLinhRoom room, IReadOnlyList<XocDiaGuest> guests, double fullness) =>
        XocDiaTuLinhVirtualPlan.ForRound(
            roundId, room, XocDiaTuLinhOptions.Production.Of(room), Window, Frame, guests, fullness, 8, 0, id => XocDiaTuLinhVirtualTable.InitialMoney(room, id));

    private static Dictionary<int, long> Crowd(XocDiaVirtualRound round)
    {
        var crowd = new Dictionary<int, long>();
        foreach (var (eid, money) in round.Frames.SelectMany(frame => frame.Crowd))
        {
            crowd[eid] = crowd.GetValueOrDefault(eid) + money;
        }

        return crowd;
    }

    private static IReadOnlyList<XocDiaGuest> Guests(int count) =>
        [.. Enumerable.Range(1, count).Select(id => new XocDiaGuest(id, $"bot{id}"))];

    private static double Median(List<long> values)
    {
        var sorted = values.Order().ToList();
        return sorted[sorted.Count / 2];
    }
}
