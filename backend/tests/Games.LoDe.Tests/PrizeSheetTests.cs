namespace Games.LoDe.Tests;

/// <summary>The two layouts, pinned against the state lottery's published sheets, and what a sheet refuses to be.</summary>
public sealed class PrizeSheetTests
{
    [Fact]
    public void The_north_layout_has_the_27_numbers_of_the_published_northern_draw()
    {
        // ĐB 1×5 · G1 1×5 · G2 2×5 · G3 6×5 · G4 4×4 · G5 6×4 · G6 3×3 · G7 4×2 (xskt.com.vn, 20–28/10/2026).
        Assert.Equal(
            [(Prize.Special, 1, 5), (Prize.First, 1, 5), (Prize.Second, 2, 5), (Prize.Third, 6, 5),
             (Prize.Fourth, 4, 4), (Prize.Fifth, 6, 4), (Prize.Sixth, 3, 3), (Prize.Seventh, 4, 2)],
            SheetLayout.North.Tiers.Select(t => (t.Prize, t.Count, t.Digits)));
        Assert.Equal(27, SheetLayout.North.Positions);
        Assert.Equal(Prize.First, SheetLayout.North.HeadPrize);
    }

    [Fact]
    public void The_central_and_south_layout_has_the_18_numbers_of_a_published_southern_draw()
    {
        // ĐB 1×6 · G1 1×5 · G2 1×5 · G3 2×5 · G4 7×5 · G5 1×4 · G6 3×4 · G7 1×3 · G8 1×2.
        Assert.Equal(
            [(Prize.Special, 1, 6), (Prize.First, 1, 5), (Prize.Second, 1, 5), (Prize.Third, 2, 5), (Prize.Fourth, 7, 5),
             (Prize.Fifth, 1, 4), (Prize.Sixth, 3, 4), (Prize.Seventh, 1, 3), (Prize.Eighth, 1, 2)],
            SheetLayout.CentralAndSouth.Tiers.Select(t => (t.Prize, t.Count, t.Digits)));
        Assert.Equal(18, SheetLayout.CentralAndSouth.Positions);
        Assert.Equal(Prize.Eighth, SheetLayout.CentralAndSouth.HeadPrize);
        Assert.Same(SheetLayout.CentralAndSouth, SheetLayout.Of(Region.Central));
        Assert.Same(SheetLayout.CentralAndSouth, SheetLayout.Of(Region.South));
        Assert.Same(SheetLayout.North, SheetLayout.Of(Region.North));
    }

    [Fact]
    public void A_sheet_keeps_its_numbers_by_prize_in_layout_order()
    {
        var sheet = TestSheets.CanTho28Oct2026;

        Assert.Equal("155455", sheet.Special);
        Assert.Equal(["02541", "36560"], sheet.NumbersOf(Prize.Third));
        Assert.Equal(["043"], sheet.NumbersOf(Prize.Seventh));
        Assert.Equal(["59"], sheet.NumbersOf(Prize.Eighth));
        Assert.Empty(TestSheets.North28Oct2026.NumbersOf(Prize.Eighth));
        Assert.Equal(new SheetPosition(Prize.Fourth, 6, "42228"), sheet.Positions[11]);
        Assert.Equal(18, sheet.Numbers.Count);
    }

    [Theory]
    [InlineData(26, "74175")]   // one number short
    [InlineData(27, "7417")]    // a special of four digits
    [InlineData(27, "741750")]  // a special of six digits on a northern sheet
    [InlineData(27, "7417a")]   // not a digit
    [InlineData(27, " 4175")]   // a space where a digit belongs
    [InlineData(27, "٧٤١٧٥")]   // digits, but not ASCII ones
    public void A_sheet_that_does_not_fit_its_layout_cannot_exist(int count, string special)
    {
        var numbers = TestSheets.North28Oct2026.Numbers.ToList();
        numbers[0] = special;

        Assert.Throws<ArgumentException>(() => new PrizeSheet(SheetLayout.North, numbers.Take(count).ToList()));
    }

    [Fact]
    public void A_drawn_number_keeps_its_leading_zeros()
    {
        var zeros = new ScriptedSource(Enumerable.Repeat(0, 200));

        var sheet = PrizeSheet.Draw(SheetLayout.CentralAndSouth, zeros);

        Assert.Equal("000000", sheet.Special);
        Assert.Equal("00", sheet.NumbersOf(Prize.Eighth)[0]);
    }

    [Fact]
    public void A_draw_takes_its_digits_prize_by_prize_number_by_number_left_to_right()
    {
        // 0 1 2 … 9 0 1 …: the special takes 01234, the first prize 56789, and so on.
        var sheet = PrizeSheet.Draw(SheetLayout.North, new ScriptedSource(Enumerable.Range(0, 200).Select(i => i % 10)));

        Assert.Equal("01234", sheet.Special);
        Assert.Equal("56789", sheet.NumbersOf(Prize.First)[0]);
        Assert.Equal(["01234", "56789"], sheet.NumbersOf(Prize.Second));
    }

    [Fact]
    public void Drawn_sheets_always_fit_their_layout_and_spread_every_digit()
    {
        var random = new SeededSource(20261028);
        var counts = new int[10];
        for (var draw = 0; draw < 2_000; draw++)
        {
            foreach (var layout in new[] { SheetLayout.North, SheetLayout.CentralAndSouth })
            {
                var sheet = PrizeSheet.Draw(layout, random);
                Assert.Equal(layout.Positions, sheet.Positions.Count);
                foreach (var digit in sheet.Special)
                {
                    counts[digit - '0']++;
                }
            }
        }

        // 2,000 × (5 + 6) = 22,000 special digits, 2,200 expected each: a fair source stays well within ±15 %.
        Assert.All(counts, count => Assert.InRange(count, 1_870, 2_530));
    }

    [Fact]
    public void Two_sheets_are_equal_only_when_every_number_is()
    {
        var copy = new PrizeSheet(SheetLayout.North, TestSheets.North28Oct2026.Numbers);
        var numbers = TestSheets.North28Oct2026.Numbers.ToList();
        numbers[26] = "40";
        var oneDigitOff = new PrizeSheet(SheetLayout.North, numbers);

        Assert.Equal(TestSheets.North28Oct2026, copy);
        Assert.Equal(TestSheets.North28Oct2026.GetHashCode(), copy.GetHashCode());
        Assert.NotEqual(TestSheets.North28Oct2026, oneDigitOff);
        Assert.False(TestSheets.North28Oct2026.Equals(null));
    }

    [Fact]
    public void The_money_source_draws_every_digit()
    {
        var crypto = new CryptoRandomSource();
        var seen = new HashSet<int>();
        for (var i = 0; i < 1_000 && seen.Count < 10; i++)
        {
            seen.Add(crypto.NextBelow(10));
        }

        Assert.Equal(10, seen.Count);
        Assert.All(seen, digit => Assert.InRange(digit, 0, 9));
    }
}

/// <summary>Plays back a script of draws, then fails loudly: a test that needs more draws than it scripted is wrong.</summary>
internal sealed class ScriptedSource(IEnumerable<int> script) : IRandomSource
{
    private readonly Queue<int> _script = new(script);

    public int NextBelow(int exclusiveMax)
    {
        var next = _script.Dequeue();
        return next >= 0 && next < exclusiveMax ? next : throw new InvalidOperationException($"Scripted {next}, outside [0, {exclusiveMax}).");
    }
}

/// <summary>A repeatable source for statistical tests (never for money — that is <see cref="CryptoRandomSource"/>).</summary>
internal sealed class SeededSource(int seed) : IRandomSource
{
    private readonly Random _random = new(seed);

    public int NextBelow(int exclusiveMax) => _random.Next(exclusiveMax);
}
