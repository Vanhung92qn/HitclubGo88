namespace Games.LoDe.Tests;

/// <summary>What each kind looks at, pinned by hand from the meaning the owner approved (docs/THIET-KE-LO-DE.md §4.2).</summary>
public sealed class BetKindsTests
{
    public static TheoryData<BetKind, int, int> Coverages => new()
    {
        // kind, northern numbers looked at, central/southern numbers looked at (0 = not offered)
        { BetKind.AnyPrize2, 27, 18 },
        { BetKind.AnyPrize3, 23, 17 },   // every number of three digits or more: not the North's G7, not the eighth
        { BetKind.AllOf2, 27, 18 },
        { BetKind.AllOf3, 27, 18 },
        { BetKind.AllOf4, 27, 18 },
        { BetKind.NoneOf4, 27, 18 },
        { BetKind.NoneOf8, 27, 18 },
        { BetKind.NoneOf10, 27, 18 },
        { BetKind.SpecialTens, 1, 1 },
        { BetKind.SpecialUnits, 1, 1 },
        { BetKind.Special2, 1, 1 },
        { BetKind.Head2, 1, 1 },
        { BetKind.HeadAndSpecial2, 2, 2 },
        { BetKind.Special3, 1, 1 },
        { BetKind.Head3, 0, 1 },
        { BetKind.HeadAndSpecial3, 0, 2 },
    };

    [Theory]
    [MemberData(nameof(Coverages))]
    public void Each_kind_looks_at_the_numbers_of_its_prizes(BetKind kind, int north, int centralAndSouth)
    {
        Assert.Equal(north, BetKinds.Coverage(kind, SheetLayout.North));
        Assert.Equal(centralAndSouth, BetKinds.Coverage(kind, SheetLayout.CentralAndSouth));
        Assert.Equal(north > 0, BetKinds.IsOffered(kind, SheetLayout.North));
        Assert.True(BetKinds.IsOffered(kind, SheetLayout.CentralAndSouth));
    }

    [Fact]
    public void Every_kind_has_its_rules()
    {
        Assert.Equal(16, BetKinds.All.Count);
        Assert.All(BetKinds.All, kind =>
        {
            Assert.InRange(BetKinds.DigitsOf(kind), 1, 3);
            var (least, most) = BetKinds.NumbersOf(kind);
            Assert.InRange(least, 1, most);
        });
        Assert.Throws<ArgumentOutOfRangeException>(() => BetKinds.DigitsOf((BetKind)99));
    }

    [Theory]
    [InlineData(BetKind.AllOf2, 2, 2)]
    [InlineData(BetKind.AllOf4, 4, 4)]
    [InlineData(BetKind.NoneOf8, 8, 8)]
    [InlineData(BetKind.NoneOf10, 10, 10)]
    [InlineData(BetKind.AnyPrize2, 1, 10)]
    [InlineData(BetKind.SpecialTens, 1, 10)]
    [InlineData(BetKind.HeadAndSpecial3, 1, 10)]
    public void Xien_da_and_truot_tickets_take_exactly_their_count_the_others_one_to_ten(BetKind kind, int least, int most) =>
        Assert.Equal((least, most), BetKinds.NumbersOf(kind));

    [Fact]
    public void Only_xien_da_and_truot_tickets_cost_once_for_the_whole_ticket()
    {
        var once = BetKinds.All.Where(kind => !BetKinds.CostsPerNumber(kind)).ToList();

        Assert.Equal([BetKind.AllOf2, BetKind.AllOf3, BetKind.AllOf4, BetKind.NoneOf4, BetKind.NoneOf8, BetKind.NoneOf10], once);
    }

    [Theory]
    [InlineData(BetKind.SpecialTens, "7")]   // 74175 → its last two are 75: tens 7
    [InlineData(BetKind.SpecialUnits, "5")]
    [InlineData(BetKind.Special2, "75")]
    [InlineData(BetKind.Special3, "175")]
    [InlineData(BetKind.AnyPrize2, "75")]
    [InlineData(BetKind.AnyPrize3, "175")]
    [InlineData(BetKind.HeadAndSpecial2, "75")]
    public void The_special_prize_shows_each_kind_its_last_digits(BetKind kind, string face)
    {
        var special = TestSheets.North28Oct2026.Positions[0];

        Assert.Equal(face, BetKinds.FaceOf(kind, SheetLayout.North, special));
    }

    [Fact]
    public void The_head_prize_is_the_first_prize_in_the_north_and_the_eighth_elsewhere()
    {
        var north = TestSheets.North28Oct2026;
        var south = TestSheets.CanTho28Oct2026;

        Assert.Equal("90", BetKinds.FaceOf(BetKind.Head2, SheetLayout.North, north.Positions[1]));       // G1 18190
        Assert.Null(BetKinds.FaceOf(BetKind.Head2, SheetLayout.North, north.Positions[23]));             // G7 58
        Assert.Equal("59", BetKinds.FaceOf(BetKind.Head2, SheetLayout.CentralAndSouth, south.Positions[17])); // G8 59
        Assert.Null(BetKinds.FaceOf(BetKind.Head2, SheetLayout.CentralAndSouth, south.Positions[1]));    // G1 71298
        Assert.Equal("043", BetKinds.FaceOf(BetKind.Head3, SheetLayout.CentralAndSouth, south.Positions[16])); // G7 043
    }

    [Fact]
    public void Lo_3_so_never_looks_at_a_number_of_two_digits()
    {
        var north = TestSheets.North28Oct2026;
        var south = TestSheets.CanTho28Oct2026;

        Assert.All(north.Positions.Where(p => p.Prize == Prize.Seventh), p => Assert.Null(BetKinds.FaceOf(BetKind.AnyPrize3, SheetLayout.North, p)));
        Assert.Null(BetKinds.FaceOf(BetKind.AnyPrize3, SheetLayout.CentralAndSouth, south.Positions[17]));
        Assert.Equal("043", BetKinds.FaceOf(BetKind.AnyPrize3, SheetLayout.CentralAndSouth, south.Positions[16]));
    }
}
