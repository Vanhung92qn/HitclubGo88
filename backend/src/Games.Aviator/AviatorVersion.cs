namespace Games.Aviator;

/// <summary>
/// The crash of a round that pops the jackpot, a version's own: from the crash the round would have flown (drawn, or laid by a lever)
/// and the round's script seed.
/// </summary>
public delegate int JackpotCrash(int crashRate, long scriptSeed);

/// <summary>
/// A version's jackpot, as the family's store needs it at a take-off that pops: the round's crash, how much longer the round rests after
/// its end (the time its client gives the jackpot), and what becomes of the bets still open at the crash.
/// </summary>
public sealed record AviatorJackpotRule
{
    public AviatorJackpotRule(JackpotCrash crash, TimeSpan rest, bool openBetsWinAtCrash)
    {
        ArgumentNullException.ThrowIfNull(crash);
        if (rest <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(rest), rest, "A round that pops rests some time longer.");
        }

        Crash = crash;
        Rest = rest;
        OpenBetsWinAtCrash = openBetsWinAtCrash;
    }

    /// <summary>The crash of a round that pops.</summary>
    public JackpotCrash Crash { get; }

    /// <summary>Added to the rest of a round that pops.</summary>
    public TimeSpan Rest { get; }

    /// <summary>
    /// A bet the bird did not carry to its automatic rate wins at the crash of a round that pops, as its client draws it (Sun Phung's,
    /// docs/THIET-KE-AVIATOR.md §17 J6); false, it loses as in any round (Classic's: its client paints it lost, docs/cong/go88/HOP-DONG-AVIATOR.md
    /// §8, the lead's question 4). The database holds the same for each game (game.aviator_version, V670).
    /// </summary>
    public bool OpenBetsWinAtCrash { get; }
}

/// <summary>
/// What a version decides that the family's store and driver need: its curve, its round's schedule, how high an ordinary round flies, and
/// its jackpot. A version without one (<see cref="Jackpot"/> null) never adds a round to a pool, decides an ask or pops, whatever its table
/// shows staked.
/// </summary>
public sealed record AviatorVersion
{
    public AviatorVersion(RateCurve curve, RoundSchedule schedule, int ordinaryCeiling, AviatorJackpotRule? jackpot)
    {
        ArgumentNullException.ThrowIfNull(curve);
        ArgumentNullException.ThrowIfNull(schedule);
        if (ordinaryCeiling <= RateCurve.Least || ordinaryCeiling > curve.Cap)
        {
            throw new ArgumentOutOfRangeException(nameof(ordinaryCeiling), ordinaryCeiling, "An ordinary round flies above 1.00 and no higher than its curve.");
        }

        Curve = curve;
        Schedule = schedule;
        OrdinaryCeiling = ordinaryCeiling;
        Jackpot = jackpot;
    }

    /// <summary>The rate its client draws: a round's full flight, and the rate a hand cashes out at. Its cap is the most any rate of it is.</summary>
    public RateCurve Curve { get; }

    /// <summary>How long the fixed parts of its rounds last.</summary>
    public RoundSchedule Schedule { get; }

    /// <summary>
    /// The most an ordinary round flies — one that does not pop, its crash drawn or laid by the admin: a draw above it crashes there. Its
    /// curve's cap for Sun Phung; ×900 for Classic, whose client lights the jackpot past ×1,000 (<see cref="Classic.ClassicRules.OrdinaryCeiling"/>).
    /// </summary>
    public int OrdinaryCeiling { get; }

    /// <summary>Its jackpot, or null for a version without one.</summary>
    public AviatorJackpotRule? Jackpot { get; }

    /// <summary>The crash an ordinary round flies for what was drawn: the draw, held at <see cref="OrdinaryCeiling"/>.</summary>
    public int OrdinaryCrash(int drawn) => Math.Min(drawn, OrdinaryCeiling);
}
