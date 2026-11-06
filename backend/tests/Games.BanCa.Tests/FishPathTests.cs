using System.Globalization;
using System.Text.Json;

namespace Games.BanCa.Tests;

/// <summary>
/// The server's path durations are the client's: 600 paths of 2, 3 and 4 points whose durations the client's own functions
/// computed (tools/banca/path-golden.mjs copies them verbatim from cc-common), compared to the last bit.
/// </summary>
public sealed class FishPathTests
{
    [Fact]
    public void Every_duration_is_the_one_the_client_computes()
    {
        var lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "PathGolden.jsonl"));
        // A check that looked at nothing would pass: the file holds 200 paths of each size.
        Assert.Equal(600, lines.Length);

        var bySize = new Dictionary<int, int>();
        foreach (var line in lines)
        {
            using var json = JsonDocument.Parse(line);
            var root = json.RootElement;
            var speed = root.GetProperty("speed").GetDouble();
            var points = root.GetProperty("points").EnumerateArray().Select(point => new PathPoint(point[0].GetDouble(), point[1].GetDouble())).ToArray();
            var expected = root.GetProperty("duration").GetDouble();

            var duration = FishPath.Of(points, speed).Duration;

            Assert.True(
                BitConverter.DoubleToInt64Bits(duration) == BitConverter.DoubleToInt64Bits(expected),
                string.Create(CultureInfo.InvariantCulture, $"{line}: the server computes {duration:R}"));
            bySize[points.Length] = bySize.GetValueOrDefault(points.Length) + 1;
        }

        Assert.Equal(200, bySize[2]);
        Assert.Equal(200, bySize[3]);
        Assert.Equal(200, bySize[4]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(5)]
    public void A_path_has_two_to_four_points(int count)
    {
        var points = Enumerable.Range(0, count).Select(i => new PathPoint(i, i)).ToArray();

        Assert.Throws<ArgumentException>(() => FishPath.Of(points, 10));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void A_path_moves_at_a_positive_speed(double speed)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => FishPath.Of([new(0, 0), new(1, 1)], speed));
    }

    [Fact]
    public void A_straight_path_takes_its_length_over_its_speed_and_moves_evenly()
    {
        var path = FishPath.Of([new(0, 0), new(300, 400)], 50);

        Assert.Equal(10, path.Duration);
        Assert.Equal(new PathPoint(0, 0), path.PositionAt(-1));
        Assert.Equal(new PathPoint(150, 200), path.PositionAt(5));
        Assert.Equal(new PathPoint(300, 400), path.PositionAt(10));
        Assert.Equal(new PathPoint(300, 400), path.PositionAt(11));
    }

    [Fact]
    public void A_curve_starts_and_ends_at_its_end_points_and_passes_near_its_middle()
    {
        var path = FishPath.Of([new(0, 0), new(500, 1000), new(1000, 0)], 100);

        Assert.Equal(new PathPoint(0, 0), path.PositionAt(0));
        Assert.Equal(new PathPoint(1000, 0), path.PositionAt(path.Duration));
        // The quadratic's top: (500, 500) at u = ½, reached at half the time by symmetry.
        var middle = path.PositionAt(path.Duration / 2);
        Assert.Equal(500, middle.X, 6);
        Assert.Equal(500, middle.Y, 6);
    }
}
