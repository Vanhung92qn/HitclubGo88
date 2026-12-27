namespace Games.NumberGame;

/// <summary>
/// One bet as a settlement reads it: whose it is, the gate, the segment it was placed at, the stake in coins and the rate it was taken
/// at (hundredths). The rate is the server's own, worked out when the bet was taken — what the client sent is only ever compared with it,
/// never paid on (the lead's, 2026-12-27).
/// </summary>
public readonly record struct NumberGamePlacedBet(long PlayerId, NumberGameBet Bet, int Segment, long Amount, int RateHundredths)
{
    /// <summary>The segment that settles it: its own, or the third for Warrior.</summary>
    public int SettlesAt => NumberGameBetTypes.SettlesAt(Bet, Segment);
}

/// <summary>A settlement: what each player gets back, and the totals (coins).</summary>
public sealed record NumberGameSettlement(IReadOnlyDictionary<long, long> ReturnedByPlayer, long Staked, long Paid)
{
    /// <summary>What the house keeps (negative when it pays out more than it took).</summary>
    public long HouseNet => Staked - Paid;
}

/// <summary>
/// Number Game 609's money rules. The client bets in K — thousands of coins — a whole number of them from <see cref="LeastStakeUnits"/> to
/// <see cref="MostStakeUnits"/> a bet (PDN:41-44, 957), and the server keeps coins. A winning bet comes back as its stake times the rate it
/// was taken at, the stake included; a stake is a whole number of K and a rate a whole number of hundredths, so every return is whole coins
/// and nothing is rounded away. Pure.
/// </summary>
public static class NumberGameRules
{
    /// <summary>The coins in one K, the unit the client counts every amount in (PDN:943 sends <c>1e3 * amount</c>).</summary>
    public const long CoinsPerUnit = 1_000;

    /// <summary>The least one bet takes, in K (PDN:41 <c>tienMin</c>).</summary>
    public const long LeastStakeUnits = 1;

    /// <summary>The most, in K (PDN:44 <c>tienMax</c>); none of the three bet prefabs overrides either.</summary>
    public const long MostStakeUnits = 5_000;

    public static bool IsStakeUnits(long units) => units is >= LeastStakeUnits and <= MostStakeUnits;

    /// <summary>Whether a number of coins is a stake: whole K, in range.</summary>
    public static bool IsStakeCoins(long coins) => coins % CoinsPerUnit == 0 && IsStakeUnits(coins / CoinsPerUnit);

    /// <summary>A stake of whole K, in coins.</summary>
    public static long CoinsOf(long units) => IsStakeUnits(units)
        ? units * CoinsPerUnit
        : throw new ArgumentOutOfRangeException(nameof(units), units, $"A bet is {LeastStakeUnits} to {MostStakeUnits} K.");

    /// <summary>What <paramref name="bet"/> comes back as on the balls out so far: its stake × its rate, or nothing.</summary>
    public static long ReturnOf(NumberGamePlacedBet bet, NumberGamePool settled)
    {
        ArgumentNullException.ThrowIfNull(settled);
        CheckBet(bet);
        return settled.Wins(bet.Bet, bet.Segment) ? checked(bet.Amount * bet.RateHundredths) / NumberGameOdds.RateScale : 0;
    }

    /// <summary>
    /// What a segment's settlement pays. <paramref name="settled"/> is the pool with that segment's ball already out, and
    /// <paramref name="bets"/> every bet of the round; only those that settle at <paramref name="segment"/> are touched — a Warrior bet of
    /// segment 1 waits for the third ball (<see cref="NumberGamePlacedBet.SettlesAt"/>).
    /// </summary>
    public static NumberGameSettlement SettleSegment(NumberGamePool settled, int segment, IReadOnlyList<NumberGamePlacedBet> bets)
    {
        ArgumentNullException.ThrowIfNull(settled);
        ArgumentNullException.ThrowIfNull(bets);
        if (segment is < 1 or > NumberGameGame.Segments)
        {
            throw new ArgumentOutOfRangeException(nameof(segment), segment, $"A round has {NumberGameGame.Segments} segments.");
        }

        if (settled.Drawn.Count != segment)
        {
            throw new ArgumentException($"Segment {segment} settles on {segment} balls, not {settled.Drawn.Count}.", nameof(settled));
        }

        var returned = new Dictionary<long, long>();
        long staked = 0;
        long paid = 0;
        foreach (var bet in bets)
        {
            if (bet.SettlesAt != segment)
            {
                continue;
            }

            var back = ReturnOf(bet, settled);
            staked = checked(staked + bet.Amount);
            paid = checked(paid + back);
            returned[bet.PlayerId] = checked(returned.GetValueOrDefault(bet.PlayerId) + back);
        }

        return new NumberGameSettlement(returned, staked, paid);
    }

    /// <summary>The whole round settled at once: every bet of every segment, on a finished draw. What the measuring test counts.</summary>
    public static NumberGameSettlement Settle(NumberGameDraw draw, IReadOnlyList<NumberGamePlacedBet> bets)
    {
        ArgumentNullException.ThrowIfNull(draw);
        ArgumentNullException.ThrowIfNull(bets);
        var settled = draw.Settled;
        var returned = new Dictionary<long, long>();
        long staked = 0;
        long paid = 0;
        foreach (var bet in bets)
        {
            var back = ReturnOf(bet, settled);
            staked = checked(staked + bet.Amount);
            paid = checked(paid + back);
            returned[bet.PlayerId] = checked(returned.GetValueOrDefault(bet.PlayerId) + back);
        }

        return new NumberGameSettlement(returned, staked, paid);
    }

    /// <summary>A bet the rules can settle: a stake of whole K in range, and a rate of whole hundredths that returns more than the stake.</summary>
    private static void CheckBet(NumberGamePlacedBet bet)
    {
        if (!IsStakeCoins(bet.Amount))
        {
            throw new ArgumentOutOfRangeException(nameof(bet), bet.Amount, "A bet's stake is a whole number of K in range.");
        }

        if (bet.RateHundredths <= NumberGameOdds.RateScale)
        {
            throw new ArgumentOutOfRangeException(nameof(bet), bet.RateHundredths, "A bet's rate returns more than its stake.");
        }

        if (bet.Segment is < 1 or > NumberGameGame.Segments)
        {
            throw new ArgumentOutOfRangeException(nameof(bet), bet.Segment, $"A round has {NumberGameGame.Segments} segments.");
        }
    }
}
