using Games.XocDia;
using Platform.GameHost.Games.XocDia;
using Platform.GameHost.Games.XocDia.TuLinh;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.XocDia;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tứ Linh's jackpot rule (<see cref="XocDiaTuLinhJackpot"/> — LAB ONLY): each gate of Hoàng Kim Long has its face (the art of
/// the room's gates), four of one face pop that face's gate and nothing else does — a round not popped never shows four of
/// one face — and the names a pop is shared to (<see cref="XocDiaJackpotNames"/>): the seated guests by their clicks, the
/// crowd's money on the gate under standing guests, to the coin.
/// </summary>
public sealed class XocDiaTuLinhJackpotTests
{
    [Fact]
    public void Each_gate_has_its_own_face_as_the_rooms_gates_draw_them()
    {
        // 4 Đỏ 2, 3 Đỏ 5, Chẵn 6, 3 Trắng 3, 4 Trắng 4, Lẻ 1 (prefab_xdtl.prefab, sprFrames_nonglow[0]).
        Assert.Equal(
            [2, 5, 6, 3, 4, 1],
            Enumerable.Range(0, XocDiaJackpotRoom.Gates).Select(XocDiaTuLinhJackpot.FaceOf));
        Assert.Equal(Enumerable.Range(0, XocDiaJackpotRoom.Gates).Select(gate => (int?)gate),
            Enumerable.Range(0, XocDiaJackpotRoom.Gates).Select(gate => XocDiaTuLinhJackpot.GateOf(XocDiaTuLinhJackpot.DiceOf(1, gate))));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaTuLinhJackpot.FaceOf((int)Gate.DoublePair));
        Assert.Null(XocDiaTuLinhJackpot.GateOf([6, 6, 6, 1]));
    }

    [Fact]
    public void A_round_not_popped_never_shows_four_of_one_face_and_shows_all_the_others_alike_on_every_host()
    {
        var seen = new Dictionary<int, int>();
        for (long roundId = 1; roundId <= 200_000; roundId++)
        {
            var dice = XocDiaTuLinhJackpot.DiceOf(roundId, null);
            Assert.Equal(4, dice.Count);
            Assert.All(dice, face => Assert.InRange(face, 1, 6));
            Assert.Null(XocDiaTuLinhJackpot.GateOf(dice));
            var key = (dice[0] * 1000) + (dice[1] * 100) + (dice[2] * 10) + dice[3];
            seen[key] = seen.GetValueOrDefault(key) + 1;
        }

        // Every one of the 1,290 is drawn, about as often (155 a time on average).
        Assert.Equal(1_290, seen.Count);
        Assert.InRange(seen.Values.Min(), 100, 155);
        Assert.InRange(seen.Values.Max(), 155, 215);
        Assert.Equal(XocDiaTuLinhJackpot.DiceOf(42, null), XocDiaTuLinhJackpot.DiceOf(42, null));
    }

    [Fact]
    public void A_pops_names_are_the_seated_guests_by_their_clicks_and_standing_guests_for_the_crowds_money_to_the_coin()
    {
        List<XocDiaGuest> standing = [.. Enumerable.Range(1, 30).Select(i => new XocDiaGuest(9_000 + i, $"s{i}"))];
        var planned = new XocDiaPlannedBets(
            [new PlacedBet(1, 101, 2, 5_000), new PlacedBet(2, 101, 2, 1_000), new PlacedBet(3, 102, 5, 2_000), new PlacedBet(4, 103, 2, 500)],
            new Dictionary<int, long> { [2] = 123_456_789, [5] = 999, [0] = 0 },
            standing,
            new Dictionary<long, string> { [101] = "g101", [102] = "g102", [103] = "g103" });

        var close = XocDiaJackpotNames.Of(77, XocDiaTuLinhJackpot.Salt, planned, XocDiaJackpotRoom.Gates);

        Assert.Equal(8_500 + 123_456_789 + 999, close.VirtualStake);
        var even = close.NamesByGate[2];
        // The seated: 101 with 6,000, 103 with 500; the crowd's 123,456,789 under twenty standing names, in thousands but the first.
        Assert.Contains(even, name => name is { PlayerId: 101, Amount: 6_000 });
        Assert.Contains(even, name => name is { PlayerId: 103, Amount: 500 });
        var crowd = even.Where(name => name.PlayerId > 9_000).ToList();
        Assert.Equal(XocDiaJackpotNames.CrowdNamesAGate, crowd.Count);
        Assert.Equal(123_456_789, crowd.Sum(name => name.Amount));
        Assert.All(crowd.Skip(1), name => Assert.Equal(0, name.Amount % XocDiaJackpotNames.Unit));
        Assert.All(crowd, name => Assert.True(name.Amount >= XocDiaJackpotNames.Unit));

        // Below a unit, one name; a gate nobody bet, nobody; the same plan, the same names.
        var odd = close.NamesByGate[5];
        Assert.Equal(999, Assert.Single(odd, name => name.PlayerId > 9_000).Amount);
        Assert.Empty(close.NamesByGate[0]);
        Assert.Equal(even, XocDiaJackpotNames.Of(77, XocDiaTuLinhJackpot.Salt, planned, XocDiaJackpotRoom.Gates).NamesByGate[2]);
        Assert.NotEqual(
            crowd.Select(name => name.PlayerId),
            XocDiaJackpotNames.Of(78, XocDiaTuLinhJackpot.Salt, planned, XocDiaJackpotRoom.Gates).NamesByGate[2].Where(name => name.PlayerId > 9_000).Select(name => name.PlayerId));

        // Nobody standing: the crowd's money is nobody's, the seated still are.
        var alone = XocDiaJackpotNames.Of(77, XocDiaTuLinhJackpot.Salt, planned with { Standing = [] }, XocDiaJackpotRoom.Gates);
        Assert.Equal([101L, 103L], alone.NamesByGate[2].Select(name => name.PlayerId).Order());
    }

    [Fact]
    public void The_driver_takes_what_the_narrator_offered_of_its_round_and_nothing_of_one_it_did_not()
    {
        var jackpot = new XocDiaTuLinhJackpot(enabled: true);
        var offered = new JackpotClose(5, new Dictionary<int, IReadOnlyList<JackpotStake>>());
        jackpot.Offer(10, offered);
        Assert.Same(offered, jackpot.CloseOf(10));
        Assert.Same(offered, jackpot.CloseOf(10));
        Assert.Same(JackpotClose.Nothing, jackpot.CloseOf(11));

        // Old offers go: some sixteen rounds are kept.
        for (long roundId = 11; roundId <= 60; roundId++)
        {
            jackpot.Offer(roundId, offered);
        }

        Assert.Same(JackpotClose.Nothing, jackpot.CloseOf(10));
        Assert.Same(offered, jackpot.CloseOf(60));
    }
}
