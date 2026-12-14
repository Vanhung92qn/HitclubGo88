using Games.BanCa.ThiemThu;

namespace Games.BanCa.Tests;

/// <summary>The catalogue is the client's (docs/HOP-DONG-BAN-CA.md §5.7): every kind it can draw, at its speed, and nothing else.</summary>
public sealed class FishKindsTests
{
    /// <summary>Thiềm Thừ's rules (400): the fish, parades and worlds these tests draw.</summary>
    private static BanCaRules ThiemThu => BanCaThiemThuRules.Rules;

    /// <summary>NodePoolConfig1993.ts:35-315, kind → speed, as the client's config holds them.</summary>
    private static readonly Dictionary<int, double> ClientSpeeds = new()
    {
        [0] = 100.5, [1] = 100.5, [2] = 80.4, [3] = 80.4, [4] = 40.2, [5] = 80.4, [6] = 80.4, [7] = 60.3, [8] = 60.3, [9] = 60.3,
        [10] = 60.3, [11] = 60.3, [12] = 60.3, [13] = 20.1, [14] = 40.2, [15] = 40.2, [16] = 60.3, [17] = 40.2, [18] = 40.2,
        [19] = 40.2, [20] = 40.2, [21] = 40.2, [22] = 20.1, [23] = 20.1, [24] = 20.1, [25] = 20.1, [27] = 20.1, [30] = 20.1,
        [31] = 20.1, [43] = 20.1, [911] = 60.3, [90] = 100.5, [91] = 100.5, [92] = 80.4, [96] = 80.4, [910] = 60.3,
    };

    /// <summary>Info_HSC.png: "Cá nhỏ" x2…x10, "Cá vừa" x12…x80, "Cá to" x100…x300, the ranges, the leaders' row.</summary>
    private static readonly Dictionary<int, (int Least, int Most)> InfoPage = new()
    {
        [0] = (2, 2), [1] = (3, 3), [2] = (4, 4), [3] = (5, 5), [4] = (6, 6), [5] = (7, 7), [6] = (8, 8), [7] = (9, 9), [8] = (10, 10),
        [9] = (12, 12), [10] = (15, 15), [11] = (18, 18), [12] = (20, 20), [13] = (25, 25), [14] = (30, 30), [15] = (20, 60),
        [16] = (50, 50), [17] = (30, 100), [18] = (80, 80), [19] = (100, 100), [20] = (60, 200), [21] = (150, 150),
        [22] = (180, 180), [23] = (220, 220), [24] = (100, 500), [25] = (300, 300), [30] = (100, 500), [31] = (100, 500),
        [90] = (4, 4), [91] = (6, 6), [92] = (8, 8), [96] = (16, 16), [910] = (30, 30),
    };

    [Fact]
    public void Every_kind_the_client_draws_is_here_at_its_speed_and_only_those()
    {
        var moving = ThiemThu.Kinds.Where(kind => kind.Role != FishRole.Boss).ToDictionary(kind => kind.Kind, kind => kind.Speed);

        Assert.Equal(ClientSpeeds.Count, moving.Count);
        Assert.All(ClientSpeeds, pair => Assert.Equal(pair.Value, moving[pair.Key]));
        Assert.Equal([FishKinds.Dragon, FishKinds.GoldenFrog], ThiemThu.Kinds.Where(kind => kind.Role == FishRole.Boss).Select(kind => kind.Kind));
    }

    [Fact]
    public void Multipliers_are_the_info_pages()
    {
        Assert.All(InfoPage, pair =>
        {
            var kind = ThiemThu.KindOf(pair.Key);
            Assert.Equal(pair.Value.Least, kind.Multiplier);
            Assert.Equal(pair.Value.Most, kind.MaxMultiplier);
        });
        Assert.Equal([15, 17, 20, 24, 30, 31], ThiemThu.Kinds.Where(kind => kind.Role == FishRole.Ranged).Select(kind => kind.Kind));
    }

    [Theory]
    [InlineData(26)]
    [InlineData(33)]
    [InlineData(34)]
    [InlineData(36)]
    [InlineData(44)]
    [InlineData(46)]
    [InlineData(47)]
    [InlineData(49)]
    [InlineData(50)]
    public void Kinds_without_client_assets_do_not_exist(int kind)
    {
        Assert.False(ThiemThu.HasKind(kind));
        Assert.Throws<ArgumentOutOfRangeException>(() => ThiemThu.KindOf(kind));
    }
}
