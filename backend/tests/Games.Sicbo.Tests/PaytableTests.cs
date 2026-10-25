namespace Games.Sicbo.Tests;

/// <summary>
/// The paytable against the client's rules image (help_info_luatchoi.png), over every roll and every gate. The oracle is
/// written from the image's sentences, not from the code under test; the per-gate sums over all 216 rolls were counted by
/// hand (docs/THIET-KE-SICBO.md) and pin the return-to-player of each gate exactly.
/// </summary>
public sealed class PaytableTests
{
    private static readonly (int Low, int High)[] Combinations =
    [
        (1, 2), (1, 3), (1, 4), (1, 5), (1, 6), (2, 3), (2, 4), (2, 5), (2, 6), (3, 4), (3, 5), (3, 6), (4, 5), (4, 6), (5, 6),
    ];

    /// <summary>"Bảng tỉ lệ trả thưởng" of the image, totals 4 to 17.</summary>
    private static readonly int[] TotalRates = [61, 31, 18, 13, 9, 7, 7, 7, 7, 9, 13, 18, 31, 61];

    public static IEnumerable<Dice> AllRolls()
    {
        for (var a = 1; a <= 6; a++)
        {
            for (var b = 1; b <= 6; b++)
            {
                for (var c = 1; c <= 6; c++)
                {
                    yield return new Dice(a, b, c);
                }
            }
        }
    }

    [Fact]
    public void Every_gate_on_every_roll_returns_what_the_rules_image_says()
    {
        var checkedPairs = 0;
        foreach (var dice in AllRolls())
        {
            int[] faces = [dice.First, dice.Second, dice.Third];
            foreach (var gate in Gates.All)
            {
                Assert.Equal(Oracle(gate.Id, faces), Paytable.ReturnMultiple(gate, dice));
                checkedPairs++;
            }
        }

        Assert.Equal(216 * 52, checkedPairs);
    }

    /// <summary>Σ over the 216 rolls of the return per coin; RTP = sum / 216.</summary>
    [Theory]
    [InlineData(1, 210)]
    [InlineData(2, 210)]
    [InlineData(3, 210)]
    [InlineData(4, 210)]
    [InlineData(5, 165)]
    [InlineData(10, 165)]
    [InlineData(11, 186)]
    [InlineData(12, 181)]
    [InlineData(17, 181)]
    [InlineData(18, 180)]
    [InlineData(32, 180)]
    [InlineData(33, 199)]
    [InlineData(38, 199)]
    [InlineData(39, 183)]
    [InlineData(40, 186)]
    [InlineData(41, 180)]
    [InlineData(42, 195)]
    [InlineData(43, 189)]
    [InlineData(44, 175)]
    [InlineData(45, 189)]
    [InlineData(46, 189)]
    [InlineData(47, 175)]
    [InlineData(48, 189)]
    [InlineData(49, 195)]
    [InlineData(50, 180)]
    [InlineData(51, 186)]
    [InlineData(52, 183)]
    public void Each_gate_returns_a_fixed_share_over_all_216_rolls(int gateId, int returnedPer216)
    {
        Assert.Equal(returnedPer216, AllRolls().Sum(dice => Paytable.ReturnMultiple(Gates.Of(gateId), dice)));
    }

    [Fact]
    public void Gates_of_one_kind_return_the_same_share()
    {
        foreach (var kind in Enum.GetValues<GateKind>().Where(kind => kind != GateKind.Total))
        {
            var shares = Gates.All.Where(gate => gate.Kind == kind)
                .Select(gate => AllRolls().Sum(dice => Paytable.ReturnMultiple(gate, dice)))
                .Distinct();
            Assert.Single(shares);
        }
    }

    [Fact]
    public void A_triple_loses_tai_xiu_even_odd_and_every_double_but_wins_its_total()
    {
        for (var face = 1; face <= 6; face++)
        {
            var triple = new Dice(face, face, face);
            for (var id = 1; id <= 10; id++)
            {
                Assert.Equal(0, Paytable.ReturnMultiple(Gates.Of(id), triple));
            }

            Assert.Equal(31, Paytable.ReturnMultiple(Gates.Of(11), triple));
            Assert.Equal(181, Paytable.ReturnMultiple(Gates.Of(11 + face), triple));
            Assert.Equal(4, Paytable.ReturnMultiple(Gates.Of(32 + face), triple));
            if (face is >= 2 and <= 5)
            {
                // 6, 9, 12 and 15 are total gates; 3 and 18 are not on the table.
                Assert.True(Paytable.ReturnMultiple(Gates.Of(35 + (3 * face)), triple) > 0);
            }
        }
    }

    [Fact]
    public void The_listed_rate_is_the_rules_table()
    {
        Assert.Equal([2, 2, 2, 2], Enumerable.Range(1, 4).Select(id => Paytable.ListedReturn(Gates.Of(id))));
        Assert.All(Enumerable.Range(5, 6), id => Assert.Equal(11, Paytable.ListedReturn(Gates.Of(id))));
        Assert.Equal(31, Paytable.ListedReturn(Gates.Of(11)));
        Assert.All(Enumerable.Range(12, 6), id => Assert.Equal(181, Paytable.ListedReturn(Gates.Of(id))));
        Assert.All(Enumerable.Range(18, 15), id => Assert.Equal(6, Paytable.ListedReturn(Gates.Of(id))));
        Assert.All(Enumerable.Range(33, 6), id => Assert.Equal(2, Paytable.ListedReturn(Gates.Of(id))));
        Assert.Equal(TotalRates, Enumerable.Range(39, 14).Select(id => Paytable.ListedReturn(Gates.Of(id))));
        Assert.All(Enumerable.Range(33, 6), id => Assert.Equal(4, Paytable.MostReturned(Gates.Of(id))));
    }

    // The image, sentence by sentence, over the client's id layout (Config3979.ts:420-473).
    private static int Oracle(int id, int[] faces)
    {
        var total = faces.Sum();
        var triple = faces.Distinct().Count() == 1;
        int Count(int face) => faces.Count(f => f == face);

        return id switch
        {
            1 => !triple && total % 2 == 0 ? 2 : 0,                  // Chẵn: tổng là số chẵn
            2 => !triple && total % 2 == 1 ? 2 : 0,                  // Lẻ: tổng là số lẻ
            3 => !triple && total is >= 11 and <= 17 ? 2 : 0,        // Tài: 11 - 17
            4 => !triple && total is >= 4 and <= 10 ? 2 : 0,         // Xỉu: 4 - 10
            >= 5 and <= 10 => Count(id - 4) == 2 ? 11 : 0,           // Đôi: 2 trong 3 mặt trùng số đã cược; bão thua
            11 => triple ? 31 : 0,                                   // Bão bất kỳ
            >= 12 and <= 17 => triple && faces[0] == id - 11 ? 181 : 0, // Bộ ba: trùng nhau và đúng số đã cược
            >= 18 and <= 32 => Count(Combinations[id - 18].Low) > 0 && Count(Combinations[id - 18].High) > 0 ? 6 : 0, // Cặp số
            >= 33 and <= 38 => Count(id - 32) switch { 1 => 2, 2 => 3, 3 => 4, _ => 0 }, // Số cụ thể: trùng 1/2/3 số
            >= 39 and <= 52 => total == id - 35 ? TotalRates[id - 39] : 0, // Tổng 4 … 17
            _ => throw new ArgumentOutOfRangeException(nameof(id)),
        };
    }
}
