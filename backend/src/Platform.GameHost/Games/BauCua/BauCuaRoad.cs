using Games.BauCua;
using Platform.Protocol.BauCua;

namespace Platform.GameHost.Games.BauCua;

/// <summary>
/// What a table's soi cầu shows its players, for its guests' talk (<see cref="BauCuaGuestLines"/>): never more than the results told.
/// </summary>
/// <param name="Streak">The animal of every one of the last rounds and how many (at least <see cref="LeastStreak"/>); null for none.</param>
/// <param name="Absent">The animal longest out of the results and for how many rounds (at least <see cref="LeastAbsent"/>); null for none.</param>
/// <param name="Repeated">The animal the last round showed twice or three times, and how many; null for none.</param>
internal readonly record struct BauCuaRoad((int Gate, int Rounds)? Streak, (int Gate, int Rounds)? Absent, (int Gate, int Count)? Repeated)
{
    /// <summary>An animal comes in 42 % of the rounds: three in a row is worth a word.</summary>
    public const int LeastStreak = 3;

    /// <summary>Seven rounds without an animal: about one round in eleven has one so.</summary>
    public const int LeastAbsent = 7;

    /// <summary>The road of <paramref name="results"/>, oldest first, each three family gates (0..5).</summary>
    public static BauCuaRoad Of(IReadOnlyList<BauCuaDice> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        if (results.Count == 0)
        {
            return default;
        }

        (int Gate, int Rounds)? streak = null;
        (int Gate, int Rounds)? absent = null;
        (int Gate, int Count)? repeated = null;
        for (var gate = 0; gate < Gates.Count; gate++)
        {
            var came = Run(results, gate, shown: true);
            if (came >= LeastStreak && came > (streak?.Rounds ?? 0))
            {
                streak = (gate, came);
            }

            var gone = Run(results, gate, shown: false);
            if (gone >= LeastAbsent && gone > (absent?.Rounds ?? 0))
            {
                absent = (gate, gone);
            }

            if (CountOf(results[^1], gate) is >= 2 and var count)
            {
                repeated = (gate, count);
            }
        }

        return new BauCuaRoad(streak, absent, repeated);
    }

    // How many of the last results, from the newest back, show the gate — or do not.
    private static int Run(IReadOnlyList<BauCuaDice> results, int gate, bool shown)
    {
        var run = 0;
        while (run < results.Count && CountOf(results[results.Count - 1 - run], gate) > 0 == shown)
        {
            run++;
        }

        return run;
    }

    private static int CountOf(BauCuaDice dice, int gate) => (dice.Die1 == gate ? 1 : 0) + (dice.Die2 == gate ? 1 : 0) + (dice.Die3 == gate ? 1 : 0);
}
