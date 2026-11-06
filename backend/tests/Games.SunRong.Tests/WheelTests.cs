namespace Games.SunRong.Tests;

/// <summary>The wheel is the client's picture, segment for segment, and shows each colour as often as the paytable prints.</summary>
public sealed class WheelTests
{
    /// <summary>
    /// Written from the measurement (docs/HOP-DONG-SUN-RONG.md §6.1: wheel.png sampled at three radii, clockwise from the pointer),
    /// not from <see cref="Wheel"/>: Y Vàng, P Hồng, R Đỏ, U Tím, B Lam, G Lục, W Trắng.
    /// </summary>
    private const string Measured = "YWGUWBWGWRWGWBWUWGWPWGWBWGWUWGWRWGWBWG";

    [Fact]
    public void Each_segment_has_the_colour_measured_on_the_clients_wheel()
    {
        Assert.Equal(Wheel.Segments, Measured.Length);
        for (var segment = 0; segment < Wheel.Segments; segment++)
        {
            Assert.Equal(Letter(Measured[segment]), Wheel.GemAt(segment));
        }
    }

    /// <summary>"TỶ LỆ XUẤT HIỆN" of the client's rules picture: 1/38, 1/38, 2/38, 3/38, 4/38, 9/38, 18/38.</summary>
    [Theory]
    [InlineData(Gem.Yellow, 1)]
    [InlineData(Gem.Pink, 1)]
    [InlineData(Gem.Red, 2)]
    [InlineData(Gem.Purple, 3)]
    [InlineData(Gem.Blue, 4)]
    [InlineData(Gem.Green, 9)]
    [InlineData(Gem.White, 18)]
    public void Each_colour_shows_as_often_as_the_rules_picture_prints(Gem gem, int segments)
    {
        Assert.Equal(segments, Wheel.CountOf(gem));
    }

    [Fact]
    public void The_segments_of_each_colour_cover_the_wheel_once()
    {
        var all = new List<int>();
        foreach (var gem in Gems.All)
        {
            var segments = Wheel.SegmentsOf(gem);
            Assert.Equal(segments.Order(), segments);
            Assert.All(segments, segment => Assert.Equal(gem, Wheel.GemAt(segment)));
            all.AddRange(segments);
        }

        Assert.Equal(Enumerable.Range(0, Wheel.Segments), all.Order());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(38)]
    public void There_is_no_segment_off_the_wheel(int segment)
    {
        Assert.False(Wheel.IsSegment(segment));
        Assert.Throws<ArgumentOutOfRangeException>(() => Wheel.GemAt(segment));
    }

    private static Gem Letter(char letter) => letter switch
    {
        'Y' => Gem.Yellow,
        'P' => Gem.Pink,
        'R' => Gem.Red,
        'U' => Gem.Purple,
        'B' => Gem.Blue,
        'G' => Gem.Green,
        'W' => Gem.White,
        _ => throw new ArgumentOutOfRangeException(nameof(letter), letter, "Not a colour letter."),
    };
}
