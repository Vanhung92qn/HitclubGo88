namespace Games.Aviator;

/// <summary>
/// The multiplier against the time flown, in whole hundredths (1.05 is 105): floor(100 · e^(speed · (1 − damping · s) · s)) at
/// s seconds, held at the cap once it reaches it. Each version's client draws its own curve between frames, so the server must
/// climb with it: a version names its two numbers and its cap (Sun Phung: <see cref="SunPhung.SunPhungRules.Curve"/>, ×100; Classic:
/// <see cref="Classic.ClassicRules.Curve"/>, ×2,000), and the family has no curve of its own. <c>Math.Exp</c> is used here and nowhere else: the table is built once per curve, and from it on every
/// rate is a whole number — what a round and the ledger keep is never recomputed from a double.
/// </summary>
public sealed class RateCurve
{
    /// <summary>The rate at take-off: 1.00.</summary>
    public const int Least = 100;

    /// <summary>
    /// The highest cap a version's curve may have: ×2,000, Classic's (docs/cong/go88/HOP-DONG-AVIATOR.md §15, the lead's question 1). The
    /// database holds every rate of the family's rows to it (V670): a version's own cap is held by its curve, here.
    /// </summary>
    public const int Ceiling = 200_000;

    // A curve slower than this to reach the cap is no round anyone plays: refused rather than built for ever.
    private const int LongestFlightMs = 600_000;

    // Rate by millisecond flown, up to the first millisecond at the cap.
    private readonly int[] _table;

    /// <summary>
    /// A curve of <paramref name="speedPerSecond"/> (the client's GAME_SPEED) slowed by <paramref name="dampingPerSecond"/>, held at
    /// <paramref name="cap"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The curve does not climb to the cap within ten minutes of flight without falling back.</exception>
    public RateCurve(double speedPerSecond, double dampingPerSecond, int cap)
    {
        if (!double.IsFinite(speedPerSecond) || speedPerSecond <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(speedPerSecond), speedPerSecond, "A curve climbs: its speed is a positive number.");
        }

        if (!double.IsFinite(dampingPerSecond) || dampingPerSecond < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(dampingPerSecond), dampingPerSecond, "A curve's damping is zero or a positive number.");
        }

        if (cap is <= Least or > Ceiling)
        {
            throw new ArgumentOutOfRangeException(nameof(cap), cap, $"A curve's cap is above {Least} and at most the family's ceiling, {Ceiling}.");
        }

        Speed = speedPerSecond;
        Damping = dampingPerSecond;
        Cap = cap;
        _table = Build(speedPerSecond, dampingPerSecond, cap);
    }

    /// <summary>The client's GAME_SPEED, per second; sent as <c>gsr</c> so the two can not differ.</summary>
    public double Speed { get; }

    /// <summary>How much the climb slows, per second of flight.</summary>
    public double Damping { get; }

    /// <summary>The most this curve climbs to, in whole hundredths: no rate of its version, a crash or a payment, is ever above it.</summary>
    public int Cap { get; }

    /// <summary>The first millisecond of a flight at the cap.</summary>
    public long FullFlightMs => _table.Length - 1;

    /// <summary>The rate after <paramref name="ms"/> milliseconds of flight: at least 1.00, at most the cap.</summary>
    public int AtMs(long ms) => ms <= 0 ? Least : ms >= _table.Length ? Cap : _table[ms];

    /// <summary>The first millisecond of a flight at which the rate has reached <paramref name="rate"/>.</summary>
    public long MsOf(int rate)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rate, Least);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rate, Cap);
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
    private static int[] Build(double speed, double damping, int cap)
    {
        var rates = new List<int>(capacity: 81_000);
        for (var ms = 0; ms <= LongestFlightMs; ms++)
        {
            var seconds = ms / 1000.0;
            var rate = (int)Math.Floor(100 * Math.Exp(speed * (1 - (damping * seconds)) * seconds));
            if (rate >= cap)
            {
                rates.Add(cap);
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
