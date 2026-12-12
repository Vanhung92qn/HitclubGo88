namespace Games.Aviator.SunPhung;

/// <summary>What happens in the sky at one moment of a flight, as frame 914 names it (<c>bId</c>, AviatorController.ts:118-124).</summary>
public enum SunPhungFlightEventKind
{
    /// <summary>Nothing passes: the bird only moves between lanes (any other number does that, AviatorGamePlay.ts:208-210).</summary>
    None = 0,

    /// <summary>A feather, which the bird takes. Five in a round is the jackpot on the client (AviatorJackpotObject.ts:193-195).</summary>
    Feather = 1,

    /// <summary>A meteorite the bird dodges.</summary>
    Meteorite = 2,

    /// <summary>The meteorite that kills. Only ever told once the round has crashed in the database.</summary>
    Crash = 3,

    /// <summary>A feather and a meteorite on one lane: the bird dodges both, and the feather does not count.</summary>
    FeatherAndMeteorite = 4,

    /// <summary>The bird goes for a feather and the meteorite kills it. As <see cref="Crash"/>: told only after the crash.</summary>
    CrashAtFeather = 5,
}

/// <summary>One moment of a flight: frame 914 without its rate. Lanes are the client's, 1..3.</summary>
/// <param name="Ms">When, in milliseconds of flight.</param>
/// <param name="Lane">The bird's lane before it moves (<c>cL</c>).</param>
/// <param name="EventLane">The lane of what passes (<c>aL</c>).</param>
/// <param name="Kind">What passes (<c>bId</c>).</param>
/// <param name="Shift">How many lanes the bird moves (<c>aId</c>): it ends on <c>Lane + Shift</c>.</param>
public readonly record struct SunPhungFlightEvent(long Ms, int Lane, int EventLane, SunPhungFlightEventKind Kind, int Shift);

/// <summary>
/// The sky of a Sun Phung flight — its feathers and meteorites, which only this version's client has — the same on every host: a
/// pure function of a seed that is drawn independently of the crash point, and that takes no crash point. 🔴 So nothing told before the crash can say anything about it (docs/THIET-KE-AVIATOR.md §3.5):
/// the signature is the guarantee, and a test holds it. The seed is a cryptographic draw; the mixing here only spreads it.
/// </summary>
public sealed class SunPhungFlightScript
{
    /// <summary>Feathers a round that does not pop may show: five is the client's jackpot (AviatorJackpotObject.ts:193-195).</summary>
    public const int MostFeathers = 4;

    /// <summary>The feathers of a round that pops the jackpot: the client's five slots (docs/THIET-KE-AVIATOR.md §17).</summary>
    public const int JackpotFeathers = 5;

    /// <summary>A popping round's five feathers come among its first this many moments after the start: by 17.5 s of flight at most.</summary>
    public const int JackpotMoments = 7;

    /// <summary>The lane a flight starts on (AviatorSpaceShip: <c>_currentLine = 1</c>, the client's 0-based middle).</summary>
    public const int FirstLane = 2;

    private const int Lanes = 3;
    private const int LeastGapMs = 1_000;
    private const int MostGapMs = 2_500;

    private readonly long _seed;
    private readonly SunPhungFlightEvent[] _events;

    private SunPhungFlightScript(long seed, SunPhungFlightEvent[] events)
    {
        _seed = seed;
        _events = events;
    }

    /// <summary>Every moment of the flight, the first at its start, each at least a second after the one before (a lane change takes 0.8 s).</summary>
    public IReadOnlyList<SunPhungFlightEvent> Events => _events;

    /// <summary>A seed for a new round, from <paramref name="source"/>.</summary>
    public static long DrawSeed(IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return ((long)source.NextBelow(int.MaxValue) << 31) | (uint)source.NextBelow(int.MaxValue);
    }

    /// <summary>The sky of a round that does not pop the jackpot: four feathers at most.</summary>
    public static SunPhungFlightScript Of(long seed) => Of(seed, jackpot: false);

    /// <summary>
    /// The sky of a round; <paramref name="jackpot"/>: a round that pops the jackpot, whose five feathers (<see cref="JackpotFeathers"/>)
    /// come among its first <see cref="JackpotMoments"/> moments and no other after them. A round that does not pop keeps the sky it always
    /// had, moment for moment. 🔴 Either way nothing here takes a crash point: the crash comes after the sky, never the other way.
    /// </summary>
    public static SunPhungFlightScript Of(long seed, bool jackpot)
    {
        var state = (ulong)seed;
        var events = new List<SunPhungFlightEvent> { new(0, FirstLane, FirstLane, SunPhungFlightEventKind.None, 0) };
        var lane = FirstLane;
        var feathers = 0;
        var moment = 0;
        var featherMoments = jackpot ? FeatherMomentsOf(seed) : 0;
        var ms = 0L;
        while (true)
        {
            ms += LeastGapMs + (long)(Next(ref state) % (MostGapMs - LeastGapMs + 1));
            if (ms >= SunPhungRules.Curve.FullFlightMs)
            {
                return new SunPhungFlightScript(seed, [.. events]);
            }

            moment++;
            var roll = Next(ref state) % 100;
            var kind = roll switch
            {
                < 20 => SunPhungFlightEventKind.None,
                < 65 => SunPhungFlightEventKind.Meteorite,
                < 80 => SunPhungFlightEventKind.Feather,
                _ => SunPhungFlightEventKind.FeatherAndMeteorite,
            };
            if (jackpot)
            {
                // The five moments drawn for the feathers are feathers; no other moment is.
                var featherHere = moment <= JackpotMoments && (featherMoments & (1 << (moment - 1))) != 0;
                kind = featherHere ? SunPhungFlightEventKind.Feather : kind == SunPhungFlightEventKind.Feather ? SunPhungFlightEventKind.Meteorite : kind;
            }
            else if (kind == SunPhungFlightEventKind.Feather && feathers == MostFeathers)
            {
                kind = SunPhungFlightEventKind.Meteorite;
            }

            // What passes comes down the bird's own lane (AviatorGamePlay.ts:223), so the bird moves out of its way; only a
            // feather, flown to the bird from its lane, lets it stay.
            var shift = ShiftFrom(lane, kind == SunPhungFlightEventKind.Feather, Next(ref state));
            var eventLane = lane;
            if (kind == SunPhungFlightEventKind.Feather)
            {
                feathers++;
                eventLane = lane + shift;
            }

            events.Add(new SunPhungFlightEvent(ms, lane, eventLane, kind, shift));
            lane += shift;
        }
    }

    /// <summary>The bird's lane at <paramref name="ms"/> of flight, as a table joined mid-flight says it (<c>cL</c>).</summary>
    public int LaneAt(long ms)
    {
        var last = _events[0];
        foreach (var flightEvent in _events)
        {
            if (flightEvent.Ms > ms)
            {
                break;
            }

            last = flightEvent;
        }

        return last.Lane + last.Shift;
    }

    /// <summary>The feathers taken by <paramref name="ms"/> of flight, as a table joined mid-flight says it (<c>cji</c>).</summary>
    public int FeathersBy(long ms) => _events.Count(e => e.Ms <= ms && e.Kind == SunPhungFlightEventKind.Feather);

    /// <summary>When the fifth feather comes, the one that pops the jackpot on the client; null for a sky with fewer.</summary>
    public long? FifthFeatherMs => _events.Where(e => e.Kind == SunPhungFlightEventKind.Feather).Skip(JackpotFeathers - 1).Select(e => (long?)e.Ms).FirstOrDefault();

    /// <summary>The moments after one time of the flight up to and including another.</summary>
    public IEnumerable<SunPhungFlightEvent> Between(long afterMs, long uptoMs) => _events.Where(e => e.Ms > afterMs && e.Ms <= uptoMs);

    /// <summary>The frame of the crash at <paramref name="ms"/>. Its shape comes from the seed alone; only telling it is the crash's.</summary>
    public SunPhungFlightEvent CrashAt(long ms)
    {
        var state = (ulong)_seed ^ 0xC7A5_11D0_0000_0000UL;
        var kind = Next(ref state) % 2 == 0 ? SunPhungFlightEventKind.Crash : SunPhungFlightEventKind.CrashAtFeather;
        var lane = LaneAt(ms);
        return new SunPhungFlightEvent(ms, lane, lane, kind, 0);
    }

    // Which of a popping round's first seven moments carry its five feathers, one bit each (bit 0 the first moment after the
    // start): five of the seven, from the seed alone, mixed apart from the sky's own draws.
    private static int FeatherMomentsOf(long seed)
    {
        var state = (ulong)seed ^ 0x5EA7_F0E5_0000_0000UL;
        var skipped = (int)(Next(ref state) % JackpotMoments);
        var also = (skipped + 1 + (int)(Next(ref state) % (JackpotMoments - 1))) % JackpotMoments;
        return ((1 << JackpotMoments) - 1) & ~(1 << skipped) & ~(1 << also);
    }

    // One of the moves the lane allows: the bird stays on the board. The middle lane has two moves, an outer lane one; staying
    // is one more when it may stay.
    private static int ShiftFrom(int lane, bool mayStay, ulong roll)
    {
        int[] moves = lane == 1 ? [1, 0] : lane == Lanes ? [-1, 0] : [-1, 1, 0];
        var count = moves.Length - (mayStay ? 0 : 1);
        return moves[(int)(roll % (ulong)count)];
    }

    // SplitMix64: not for money, only to spread the seed.
    private static ulong Next(ref ulong state)
    {
        state += 0x9E37_79B9_7F4A_7C15UL;
        var z = state;
        z = (z ^ (z >> 30)) * 0xBF58_476D_1CE4_E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D0_49BB_1331_11EBUL;
        return z ^ (z >> 31);
    }
}
