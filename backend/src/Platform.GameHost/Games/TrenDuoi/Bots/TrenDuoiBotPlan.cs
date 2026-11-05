using Games.TrenDuoi;

namespace Platform.GameHost.Games.TrenDuoi.Bots;

/// <summary>How often bots play one stake: a session so often at the evening peak, the day's curve thinning it.</summary>
internal sealed record TrenDuoiBotPool(long Stake, TimeSpan PeakEvery);

/// <summary>What one bot's session aims for: it stops once its credit reaches <see cref="StopAt"/> or after <see cref="MostGuesses"/>.</summary>
internal sealed record TrenDuoiBotGoal(int MostGuesses, long StopAt);

/// <summary>
/// The owner's numbers for Trên Dưới's bots (approved 2026-11-05, docs/THIET-KE-TREN-DUOI.md §16): each jackpot grows 3% of its
/// seed a day by the share every session already gives it (V180's contribute_bp), the bots playing as often as that takes; a bot
/// plays as a careful player would, from the card showing only (CLAUDE.md rule 17), and never pops on its own.
/// </summary>
internal static class TrenDuoiBotPlan
{
    /// <summary>The growth the bots give a jackpot, in parts of ten thousand of its seed a day: the owner's 3%.</summary>
    public const int GrowthBpPerDay = 300;

    /// <summary>A bot guesses at least once, at most this many times a session.</summary>
    public const int MostGuessesEver = 6;

    /// <summary>The credit a bot stops at, in percent of its stake: from 150% to 400%.</summary>
    private const int LeastStopPercent = 150;
    private const int MostStopPercent = 400;

    /// <summary>How often a bot guesses the side with fewer winning values, in percent: a person's whim now and then.</summary>
    private const int WhimPercent = 15;

    /// <summary>The fewest seconds between two sessions of a stake at the peak: a plan asking for more is refused (rule 16).</summary>
    private const long LeastPeakEveryMs = 10_000;

    /// <summary>
    /// The plan of one stake: sessions a day = seed × 3% ÷ what a session puts in the jackpot, spread over the day's curve.
    /// Throws when a session puts nothing in it, or would have to come more often than every ten seconds at the peak.
    /// </summary>
    public static TrenDuoiBotPool For(long stake, long seed, int contributeBp, long peakSecondsADay)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(seed);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(peakSecondsADay);
        if (!SessionRules.IsStake(stake))
        {
            throw new ArgumentException($"{stake} is not one of the game's stakes.", nameof(stake));
        }

        var contribution = SessionRules.Contribution(stake, contributeBp);
        if (contribution < 1)
        {
            throw new InvalidOperationException($"A session of {stake} puts nothing in its jackpot ({contributeBp} in ten thousand): no number of sessions grows it.");
        }

        // Whole milliseconds: peak seconds a day × 1000 × contribution ÷ (seed × growth ÷ 10 000), rounded half up.
        var numerator = checked(peakSecondsADay * 1000 * contribution * Paytable.FactorScale);
        var denominator = checked(seed * GrowthBpPerDay);
        var peakEveryMs = (numerator + (denominator / 2)) / denominator;
        if (peakEveryMs < LeastPeakEveryMs)
        {
            throw new InvalidOperationException($"The jackpot of {stake} would need a bot's session every {peakEveryMs} ms at the peak to grow {GrowthBpPerDay} a day.");
        }

        return new TrenDuoiBotPool(stake, TimeSpan.FromMilliseconds(peakEveryMs));
    }

    /// <summary>A session's goal: one to six guesses, a credit of 1.5 to 4 times the stake.</summary>
    public static TrenDuoiBotGoal Goal(long stake, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var guesses = 1 + random.NextBelow(MostGuessesEver);
        var percent = LeastStopPercent + random.NextBelow(MostStopPercent - LeastStopPercent + 1);
        return new TrenDuoiBotGoal(guesses, checked(stake * percent / 100));
    }

    /// <summary>
    /// The guess from the card showing: the side more values win, a coin for a seven; now and then the other side, if it can be
    /// guessed at all. Never a guess the card does not allow.
    /// </summary>
    public static Direction Choose(Card current, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var up = Paytable.WinningValues(current, Direction.Up);
        var down = Paytable.WinningValues(current, Direction.Down);
        if (up == 0)
        {
            return Direction.Down;
        }

        if (down == 0)
        {
            return Direction.Up;
        }

        var favoured = up > down ? Direction.Up : down > up ? Direction.Down : (random.NextBelow(2) == 0 ? Direction.Up : Direction.Down);
        var other = favoured == Direction.Up ? Direction.Down : Direction.Up;
        return random.NextBelow(100) < WhimPercent ? other : favoured;
    }

    /// <summary>Whether the bot stops now: never before its first guess, then at its goal's credit or guesses.</summary>
    public static bool Stops(int guesses, long credit, TrenDuoiBotGoal goal)
    {
        ArgumentNullException.ThrowIfNull(goal);
        return guesses >= 1 && (credit >= goal.StopAt || guesses >= goal.MostGuesses);
    }
}
