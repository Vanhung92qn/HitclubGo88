namespace Games.Aviator;

/// <summary>
/// The multiplier against the time flown, in whole hundredths (1.05 is 105): floor(100 · e^(speed · (1 − damping · s) · s)) at
/// s seconds, held at the cap once it reaches it. Each version's client draws its own curve between frames, so the server must
/// climb with it: a version names its two numbers (Sun Phung: <see cref="SunPhung.SunPhungRules.Curve"/>), and the family has no
/// curve of its own. <c>Math.Exp</c> is used here and nowhere else: the table is built once per curve, and from it on every
/// rate is a whole number — what a round and the ledger keep is never recomputed from a double.
/// </summary>
public sealed class RateCurve
{
    /// <summary>The rate at take-off: 1.00.</summary>
    public const int Least = 100;

    /// <summary>The cap, 100.00: the client shows no more (AviatorGamePlayPanel.ts:494-495), the rules' "tối đa x100".</summary>
    public const int Most = 10_000;

    // A curve slower than this to reach the cap is no round anyone plays: refused rather than built for ever.
    private const int LongestFlightMs = 600_000;

    // Rate by millisecond flown, up to the first millisecond at the cap.
    private readonly int[] _table;

    /// <summary>A curve of <paramref name="speedPerSecond"/> (the client's GAME_SPEED) slowed by <paramref name="dampingPerSecond"/>.</summary>
    /// <exception cref="ArgumentException">The curve does not climb to the cap within ten minutes of flight without falling back.</exception>
    public RateCurve(double speedPerSecond, double dampingPerSecond)
    {
        if (!double.IsFinite(speedPerSecond) || speedPerSecond <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(speedPerSecond), speedPerSecond, "A curve climbs: its speed is a positive number.");
        }

        if (!double.IsFinite(dampingPerSecond) || dampingPerSecond < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(dampingPerSecond), dampingPerSecond, "A curve's damping is zero or a positive number.");
        }

        Speed = speedPerSecond;
        Damping = dampingPerSecond;
        _table = Build(speedPerSecond, dampingPerSecond);
    }

    /// <summary>The client's GAME_SPEED, per second; sent as <c>gsr</c> so the two can not differ.</summary>
    public double Speed { get; }

    /// <summary>How much the climb slows, per second of flight.</summary>
    public double Damping { get; }

    /// <summary>The first millisecond of a flight at the cap.</summary>
    public long FullFlightMs => _table.Length - 1;

    /// <summary>The rate after <paramref name="ms"/> milliseconds of flight: at least 1.00, at most the cap.</summary>
    public int AtMs(long ms) => ms <= 0 ? Least : ms >= _table.Length ? Most : _table[ms];

    /// <summary>The first millisecond of a flight at which the rate has reached <paramref name="rate"/>.</summary>
    public long MsOf(int rate)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rate, Least);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rate, Most);
        var (below, above) = (-1, _table.Length - 1);
        while (above - below > 1)
        {
            var middle = below + ((above - below) / 2);
            if (_table[middle] >= rate)
            {
                above = middle;
            }
            else
            {
                below = middle;
            }
        }

        return above;
    }

    // The table must climb without falling back, or MsOf's search would lie: a damping that turns the curve before the cap is refused.
    private static int[] Build(double speed, double damping)
    {
        var rates = new List<int>(capacity: 81_000);
        for (var ms = 0; ms <= LongestFlightMs; ms++)
        {
            var seconds = ms / 1000.0;
            var rate = (int)Math.Floor(100 * Math.Exp(speed * (1 - (damping * seconds)) * seconds));
            if (rate >= Most)
            {
                rates.Add(Most);
                return [.. rates];
            }

            if (ms > 0 && rate < rates[^1])
            {
                throw new ArgumentException($"The curve falls back at {ms} ms, before it reaches the cap.", nameof(damping));
            }

            rates.Add(rate);
        }

        throw new ArgumentException($"The curve does not reach the cap within {LongestFlightMs} ms of flight.", nameof(speed));
    }
}
