namespace Games.BanCa;

/// <summary>A point of a fish's path, in design pixels of the bottom seats' frame: origin bottom-left, x right, y up.</summary>
public readonly record struct PathPoint(double X, double Y);

/// <summary>
/// A fish's path as the client moves it (docs/HOP-DONG-BAN-CA.md §5.2): two points are a straight segment, three a quadratic
/// and four a cubic Bézier. The client samples a curve at a hundredth of its parameter and moves along the samples at the
/// kind's speed, so the path's duration is the length of that polyline over the speed — computed here with the client's own
/// arithmetic, in its order (gfMoveByTwoPoints.ts:24; gfMoveByThreePoints.ts:17-31, 87-95; gfMoveByFourPoints.ts:14-23;
/// gfUtilities.ts:46-48), so that the server knows when the client's fish reaches its end.
/// </summary>
public sealed class FishPath
{
    /// <summary>gfMoveByPoints.totalPoints: the samples of a curve.</summary>
    public const int Samples = 100;

    /// <summary>gfMoveByPoints.fragment, as the client computes it (1 / 100, then multiplied — never divided — by the index).</summary>
    private const double Fragment = 1.0 / Samples;

    private readonly PathPoint[] _points;
    private readonly PathPoint[] _samples;
    private readonly double[] _durations;

    private FishPath(PathPoint[] points, double speed)
    {
        _points = points;
        Speed = speed;
        if (points.Length == 2)
        {
            _samples = points;
            _durations = [0, Distance(points[0], points[1]) / speed];
        }
        else
        {
            // gfMoveByThreePoints: points[0] is the raw first point, points[l] the curve at l·fragment; each segment's time is
            // added on its own (durations[l] = durations[l − 1] + length / speed), which is the client's rounding.
            _samples = new PathPoint[Samples + 1];
            _durations = new double[Samples + 1];
            _samples[0] = points[0];
            for (var l = 1; l <= Samples; l++)
            {
                _samples[l] = PositionOnCurve(points, l * Fragment);
                _durations[l] = _durations[l - 1] + (Distance(_samples[l - 1], _samples[l]) / speed);
            }
        }
    }

    /// <summary>The control points, as they go on the wire (`pos`).</summary>
    public IReadOnlyList<PathPoint> Points => _points;

    /// <summary>The kind's speed, in design pixels a second.</summary>
    public double Speed { get; }

    /// <summary>The seconds the client takes from the first point to the last, its fish alive and moving all along.</summary>
    public double Duration => _durations[^1];

    /// <summary>A path of 2, 3 or 4 points at a positive speed: any other count throws in the client and loses the rest of its frame.</summary>
    public static FishPath Of(IReadOnlyList<PathPoint> points, double speed)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count is < 2 or > 4)
        {
            throw new ArgumentException("A fish's path has 2, 3 or 4 points (gfBaseFish.ts:128).", nameof(points));
        }

        if (!(speed > 0) || double.IsInfinity(speed))
        {
            throw new ArgumentOutOfRangeException(nameof(speed), speed, "A moving fish has a positive speed.");
        }

        return new FishPath([.. points], speed);
    }

    /// <summary>
    /// Where the fish is <paramref name="seconds"/> after its start: the client's mapping of time to the sampled table
    /// (gfMoveByThreePoints.map), then the curve; a straight path interpolates its segment. Clamped to the path's ends.
    /// </summary>
    public PathPoint PositionAt(double seconds)
    {
        if (!(seconds > 0))
        {
            return _points[0];
        }

        if (seconds >= Duration)
        {
            return _points[^1];
        }

        if (_points.Length == 2)
        {
            var share = seconds / Duration;
            return new PathPoint(_points[0].X + ((_points[1].X - _points[0].X) * share), _points[0].Y + ((_points[1].Y - _points[0].Y) * share));
        }

        var index = 0;
        while (index < Samples && _durations[index + 1] < seconds)
        {
            index++;
        }

        var fraction = (seconds - _durations[index]) / (_durations[index + 1] - _durations[index]);
        return PositionOnCurve(_points, (index + fraction) / Samples);
    }

    /// <summary>gfUtilities.v2Distance: the square root of the summed squared differences.</summary>
    internal static double Distance(PathPoint from, PathPoint to)
    {
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    private static PathPoint PositionOnCurve(PathPoint[] points, double u) => points.Length == 3
        ? new PathPoint(Quadratic(u, points[0].X, points[1].X, points[2].X), Quadratic(u, points[0].Y, points[1].Y, points[2].Y))
        : new PathPoint(Cubic(u, points[0].X, points[1].X, points[2].X, points[3].X), Cubic(u, points[0].Y, points[1].Y, points[2].Y, points[3].Y));

    /// <summary>gfMoveByThreePoints.bezier, term for term.</summary>
    private static double Quadratic(double t, double p0, double p1, double p2) =>
        ((1 - t) * (1 - t) * p0) + (2 * (1 - t) * t * p1) + (t * t * p2);

    /// <summary>gfMoveByFourPoints.bezier, term for term: the cubic Bernstein form, expanded as the client writes it.</summary>
    private static double Cubic(double u, double p0, double p1, double p2, double p3)
    {
        var square = u * u;
        return p0
            + (((3 * -p0) + (u * ((3 * p0) - (p0 * u)))) * u)
            + (((3 * p1) + (u * ((-6 * p1) + (3 * p1 * u)))) * u)
            + (((3 * p2) - (3 * p2 * u)) * square)
            + (p3 * (square * u));
    }
}
