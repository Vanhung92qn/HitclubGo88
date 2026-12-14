using Games.BanCa.ThiemThu;

namespace Games.BanCa.Tests;

/// <summary>The approved rooms (Q2, Q3) and the client's limits on bullet levels.</summary>
public sealed class RoomsTests
{
    /// <summary>Thiềm Thừ's rules (400): the fish, parades and worlds these tests draw.</summary>
    private static BanCaRules ThiemThu => BanCaThiemThuRules.Rules;

    [Fact]
    public void The_approved_rooms_meet_the_clients_limits()
    {
        Rooms.Validate(ThiemThu, Rooms.Defaults);

        Assert.Equal([RoomKind.Normal, RoomKind.Dragon, RoomKind.Frog], Rooms.Defaults.Select(room => room.Kind));
        Assert.All(Rooms.Defaults, room => Assert.Equal(9_600, room.RtpBasisPoints));
        Assert.Equal(100, Rooms.Of(Rooms.Defaults, RoomKind.Normal).LeastBet);
        Assert.Equal(100_000, Rooms.Of(Rooms.Defaults, RoomKind.Normal).Bets[^1]);
        Assert.Equal(1_000, Rooms.Of(Rooms.Defaults, RoomKind.Dragon).LeastBet);
        Assert.Equal(1_000_000, Rooms.Of(Rooms.Defaults, RoomKind.Frog).Bets[^1]);
    }

    [Fact]
    public void Eleven_levels_crash_the_client()
    {
        var eleven = Enumerable.Range(1, 11).Select(level => (long)level * 100).ToArray();

        Assert.Throws<ArgumentException>(() => Rooms.Validate(ThiemThu, [new RoomRules(RoomKind.Normal, eleven, 9_600)]));
    }

    [Fact]
    public void Every_room_has_as_many_levels_because_the_client_never_shortens_its_list()
    {
        Assert.Throws<ArgumentException>(() => Rooms.Validate(ThiemThu,
        [
            new RoomRules(RoomKind.Normal, [100, 200, 500], 9_600),
            new RoomRules(RoomKind.Dragon, [1_000, 2_000], 9_600),
        ]));
    }

    [Theory]
    [InlineData(new long[] { 200, 100 })]
    [InlineData(new long[] { 100, 100 })]
    [InlineData(new long[] { 0, 100 })]
    [InlineData(new long[] { 9_007_199_254_740_992 })]
    [InlineData(new long[] { CatchOdds.MostBet + 1 })]
    public void Levels_rise_and_stay_exact(long[] bets)
    {
        Assert.Throws<ArgumentException>(() => Rooms.Validate(ThiemThu, [new RoomRules(RoomKind.Normal, bets, 9_600)]));
    }

    [Fact]
    public void The_largest_bullet_still_pays_the_largest_catch_exactly()
    {
        Rooms.Validate(ThiemThu, [new RoomRules(RoomKind.Normal, [CatchOdds.MostBet], 9_600)]);

        Assert.Equal(900_719_925_474L, CatchOdds.MostBet);
        Assert.Equal(9_007_199_254_740_000L, new CatchOutcome(true, CatchOdds.MostMultiplier).PayFor(CatchOdds.MostBet));
    }

    [Theory]
    [InlineData("1", RoomKind.Normal)]
    [InlineData("3", RoomKind.Dragon)]
    [InlineData("4", RoomKind.Frog)]
    public void A_lobby_button_names_a_room(string kindId, RoomKind room)
    {
        Assert.True(Rooms.TryParse(kindId, out var parsed));
        Assert.Equal(room, parsed);
    }

    [Theory]
    [InlineData("2")]
    [InlineData("0")]
    [InlineData("5")]
    [InlineData("")]
    [InlineData(" 1")]
    [InlineData("-1")]
    [InlineData("x")]
    [InlineData(null)]
    public void Anything_else_names_no_room(string? kindId)
    {
        Assert.False(Rooms.TryParse(kindId, out _));
    }
}
