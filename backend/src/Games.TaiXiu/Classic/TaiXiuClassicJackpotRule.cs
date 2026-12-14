namespace Games.TaiXiu.Classic;

/// <summary>
/// Tài Xỉu's virtual jackpot (docs/THIET-KE-HU.md §13.8, LAB ONLY): the gate a pop is asked on is a side, numbered as the side
/// (<see cref="Side.Tai"/> 1, <see cref="Side.Xiu"/> 2 — the client's <c>eid</c>), and a pop lays that side's pattern: Tài
/// 6-6-6, Xỉu 1-1-1. What a round adds to the pool is taken from one number, <see cref="ContributionBase"/>. Pure.
/// </summary>
public static class TaiXiuClassicJackpotRule
{
    /// <summary>The dice a pop on <paramref name="gate"/> lays. Any gate but 1 or 2 is a fault.</summary>
    public static Dice DiceFor(int gate) => gate switch
    {
        (int)Side.Tai => new Dice(6, 6, 6),
        (int)Side.Xiu => new Dice(1, 1, 1),
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "A Tài Xỉu jackpot gate is 1 (Tài) or 2 (Xỉu)."),
    };

    /// <summary>The pop's dice as its ask stores them (game.jackpot_pop.results): the three faces, in order.</summary>
    public static IReadOnlyList<int> ResultsFor(int gate)
    {
        var dice = DiceFor(gate);
        return [dice.First, dice.Second, dice.Third];
    }

    /// <summary>
    /// The coins a round adds to the pool from (docs/THIET-KE-HU.md §3): every matched coin of the round, both sides, whoever
    /// staked it — the crowd's and the bots' too. The one place this is decided. Balancing does not depend on the dice, so
    /// any outcome of the round's bets gives the same number.
    /// </summary>
    public static long ContributionBase(RoundOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        var matched = 0L;
        foreach (var player in outcome.Players)
        {
            matched = checked(matched + player.Matched);
        }

        return matched;
    }
}
