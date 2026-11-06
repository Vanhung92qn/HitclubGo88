namespace Games.Sicbo;

/// <summary>Which admin lever decided a close (docs/THIET-KE-SICBO-ADMIN.md §3.2): the set result first, then auto-lose.</summary>
public enum Lever
{
    /// <summary>The admin's set result for the round (game.sicbo_result_override).</summary>
    SetResult = 1,

    /// <summary>The auto-lose dial (game.result_control) struck.</summary>
    AutoLose = 2,
}

/// <summary>
/// The admin's set result for one round: three dice in the order the client draws them, and a bonus or none. A bonus falls on
/// a gate the dice WIN, of a kind the database lets a bonus fall on (V014's ck_sicbo_round_bonus: a double, a two-dice
/// combination or a total — <see cref="BonusOdds.Approved"/>'s kinds), ×2, ×5, ×10 or ×88 (<see cref="RoundBonus"/>). One
/// copy of the rules: the admin checks an order with <see cref="Of"/> before it is written, the close checks it again.
/// </summary>
public sealed record ResultOrder
{
    private ResultOrder(Dice dice, RoundBonus? bonus)
    {
        Dice = dice;
        Bonus = bonus;
    }

    public Dice Dice { get; }

    public RoundBonus? Bonus { get; }

    /// <summary>The order, or <see cref="ArgumentException"/> when its bonus is on a gate the dice lose or of a kind no bonus falls on.</summary>
    public static ResultOrder Of(Dice dice, RoundBonus? bonus)
    {
        if (bonus is { } given)
        {
            if (!BonusOdds.Approved.IsEligible(Gates.Of(given.GateId).Kind))
            {
                throw new ArgumentException($"A bonus falls on a double, a two-dice combination or a total, not on gate {given.GateId}.", nameof(bonus));
            }

            if (!Gates.Winning(dice).Contains(given.GateId))
            {
                throw new ArgumentException($"The bonus is on gate {given.GateId}, which {dice} does not win.", nameof(bonus));
            }
        }

        return new ResultOrder(dice, bonus);
    }
}

/// <summary>
/// What a close lays: the dice and bonus the round settles on, which lever chose them, and whether they differ from the
/// result drawn at the open (<see cref="Steered"/>: the MD5 shown before the bets no longer opens with them).
/// </summary>
public sealed record CloseDecision(Lever Lever, Dice Dice, RoundBonus? Bonus, bool Steered);

/// <summary>
/// The admin's levers at a round's close (docs/THIET-KE-SICBO-ADMIN.md §3.2, docs/THIET-KE-ADMIN-CAN-THIEP.md §3.3), in order:
/// <list type="number">
/// <item>a set result for the round lays its dice and bonus — marked steered only when they differ from what was drawn;</item>
/// <item>else auto-lose, only with bets on the table and when its dial strikes: the most the house can keep without a bonus
///   (<see cref="AutoLose.Worst"/>, the owner's Q3: a forced round has no bonus). The drawn result that keeps that much
///   already — bonus and all — stands; drawn dice that keep it only without their bonus stand without the bonus; otherwise
///   the forced dice, no bonus;</item>
/// <item>else nothing: the drawn result stands (null).</item>
/// </list>
/// Pure: the bets, the dial and the random source are handed in (a cryptographic one for money, CLAUDE.md rule 15). The roll
/// of the dial is drawn only when the round has bets and no set result.
/// </summary>
public static class CloseLevers
{
    public static CloseDecision? Decide(
        Dice drawnDice,
        RoundBonus? drawnBonus,
        ResultOrder? order,
        int autoLosePercent,
        IReadOnlyList<PlacedBet> bets,
        IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(random);
        if (order is not null)
        {
            return new CloseDecision(Lever.SetResult, order.Dice, order.Bonus, order.Dice != drawnDice || order.Bonus != drawnBonus);
        }

        if (bets.Count == 0 || !AutoLose.Strikes(autoLosePercent, random.NextBelow(100)))
        {
            return null;
        }

        var stakes = Preview.StakesByGate(bets);
        var best = AutoLose.MostKept(stakes);
        if (Preview.HouseNetOf(stakes, drawnDice, drawnBonus) == best)
        {
            return new CloseDecision(Lever.AutoLose, drawnDice, drawnBonus, Steered: false);
        }

        if (drawnBonus is not null && Preview.HouseNetOf(stakes, drawnDice, null) == best)
        {
            return new CloseDecision(Lever.AutoLose, drawnDice, null, Steered: true);
        }

        return new CloseDecision(Lever.AutoLose, AutoLose.Worst(stakes, random), null, Steered: true);
    }
}

/// <summary>
/// Admin "auto thua" for Sicbo, a game banked by the house (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2): the dice that keep the house
/// the most over the round's bets, without a bonus. All 216 ORDERED rolls are weighed, so a tie is broken among rolls as the
/// dice throw them — a roll of three different faces six times as likely as a triple, and in any order (Bầu Cua's weighs 56
/// sorted ones). A gate nobody backed wins; backing every gate just yields the house's least loss. Pure.
/// </summary>
public static class AutoLose
{
    /// <summary>The most the house can keep over <paramref name="stakes"/> (by gate), without a bonus.</summary>
    public static long MostKept(IReadOnlyDictionary<int, long> stakes) => Weigh(stakes).Best;

    /// <summary>The roll that keeps the house the most over <paramref name="stakes"/>, a tie drawn evenly by <paramref name="tieBreak"/>.</summary>
    public static Dice Worst(IReadOnlyDictionary<int, long> stakes, IRandomSource tieBreak)
    {
        ArgumentNullException.ThrowIfNull(tieBreak);
        var rolls = Weigh(stakes).Rolls;
        return rolls[tieBreak.NextBelow(rolls.Count)];
    }

    /// <summary>
    /// Whether this round is forced to lose, given the standing percentage and a uniform roll in [0, 100): percent ≤ 0 never
    /// strikes (off), ≥ 100 always; otherwise the round is forced when roll &lt; percent. The caller draws the roll from a
    /// cryptographic source (CLAUDE.md rule 15).
    /// </summary>
    public static bool Strikes(int percent, int roll)
    {
        if (percent <= 0)
        {
            return false;
        }

        if (percent >= 100)
        {
            return true;
        }

        return roll < percent;
    }

    private static (long Best, List<Dice> Rolls) Weigh(IReadOnlyDictionary<int, long> stakes)
    {
        ArgumentNullException.ThrowIfNull(stakes);
        var best = long.MinValue;
        var rolls = new List<Dice>();
        foreach (var dice in Preview.AllRolls)
        {
            var net = Preview.HouseNetOf(stakes, dice, null);
            if (net > best)
            {
                best = net;
                rolls.Clear();
                rolls.Add(dice);
            }
            else if (net == best)
            {
                rolls.Add(dice);
            }
        }

        return (best, rolls);
    }
}

/// <summary>
/// "If the round came out so": the house's net on a result, over the money on each gate. Exact to the coin: what a bet gets
/// back is its stake times a whole multiple (<see cref="RoundRules.Settle"/>: no division), so one bet of a gate's total stands
/// for every bet on it.
/// </summary>
public static class Preview
{
    /// <summary>The 216 rolls, in order 1-1-1, 1-1-2, … 6-6-6.</summary>
    public static IReadOnlyList<Dice> AllRolls { get; } = BuildRolls();

    /// <summary>The stake on each gate (gates nobody bet left out).</summary>
    public static IReadOnlyDictionary<int, long> StakesByGate(IEnumerable<PlacedBet> bets)
    {
        ArgumentNullException.ThrowIfNull(bets);
        var stakes = new SortedDictionary<int, long>();
        foreach (var bet in bets)
        {
            stakes.TryGetValue(bet.GateId, out var stake);
            stakes[bet.GateId] = checked(stake + bet.Amount);
        }

        return stakes;
    }

    /// <summary>The round settled on <paramref name="dice"/> and <paramref name="bonus"/>, one bet a gate (bet id = gate id, player 0).</summary>
    public static RoundOutcome Of(IReadOnlyDictionary<int, long> stakes, Dice dice, RoundBonus? bonus)
    {
        ArgumentNullException.ThrowIfNull(stakes);
        var bets = stakes
            .Where(stake => stake.Value != 0)
            .OrderBy(stake => stake.Key)
            .Select(stake => new PlacedBet(stake.Key, 0, stake.Key, stake.Value))
            .ToList();
        return RoundRules.Settle(bets, dice, bonus);
    }

    public static long HouseNetOf(IReadOnlyDictionary<int, long> stakes, Dice dice, RoundBonus? bonus) => Of(stakes, dice, bonus).HouseNet;

    private static Dice[] BuildRolls()
    {
        var rolls = new List<Dice>(216);
        for (var first = 1; first <= 6; first++)
        {
            for (var second = 1; second <= 6; second++)
            {
                for (var third = 1; third <= 6; third++)
                {
                    rolls.Add(new Dice(first, second, third));
                }
            }
        }

        return [.. rolls];
    }
}
