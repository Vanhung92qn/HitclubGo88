namespace Games.Aviator;

/// <summary>
/// The crash of a round that pops the jackpot, a version's own: from the crash the round would have flown (drawn, or laid by a lever)
/// and the round's script seed.
/// </summary>
public delegate int JackpotCrash(int crashRate, long scriptSeed);

/// <summary>
/// A version's jackpot, as the family's store needs it at a take-off that pops: the round's crash, and how much longer the round
/// rests after its end, the time its client gives the jackpot.
/// </summary>
public sealed record AviatorJackpotRule
{
    public AviatorJackpotRule(JackpotCrash crash, TimeSpan rest)
    {
        ArgumentNullException.ThrowIfNull(crash);
        if (rest <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(rest), rest, "A round that pops rests some time longer.");
        }

        Crash = crash;
        Rest = rest;
    }

    /// <summary>The crash of a round that pops.</summary>
    public JackpotCrash Crash { get; }

    /// <summary>Added to the rest of a round that pops.</summary>
    public TimeSpan Rest { get; }
}

/// <summary>
/// What a version decides that the family's store needs: its curve, and its jackpot. A version without one (<see cref="Jackpot"/>
/// null) never adds a round to a pool, decides an ask or pops, whatever its table shows staked.
/// </summary>
public sealed record AviatorVersion
{
    public AviatorVersion(RateCurve curve, AviatorJackpotRule? jackpot)
    {
        ArgumentNullException.ThrowIfNull(curve);
        Curve = curve;
        Jackpot = jackpot;
    }

    /// <summary>The rate its client draws: a round's full flight, and the rate a hand cashes out at.</summary>
    public RateCurve Curve { get; }

    /// <summary>Its jackpot, or null for a version without one.</summary>
    public AviatorJackpotRule? Jackpot { get; }
}
