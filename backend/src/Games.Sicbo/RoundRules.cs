using Platform.Core.Ledger;

namespace Games.Sicbo;

/// <summary>One bet as it was taken: <see cref="BetId"/> orders bets by placement.</summary>
public readonly record struct PlacedBet(long BetId, long PlayerId, int GateId, long Amount);

/// <summary>What one bet got back: 0 when its gate lost.</summary>
public readonly record struct BetResult(long BetId, long PlayerId, int GateId, long Amount, long Returned);

/// <summary>One player's round: everything they staked, on every gate, and everything the round gives back.</summary>
public readonly record struct PlayerOutcome(long PlayerId, long Stake, long Returned)
{
    public long Net => Returned - Stake;
}

/// <param name="Raised">The gates Tụ Phú Quý raised at the close, ascending; empty for a version without it.</param>
/// <param name="WinningGates">Every gate the dice win, ascending — whether anyone bet on it or not.</param>
/// <param name="Bets">Every bet, in placement order.</param>
/// <param name="Players">Every player of the round, by player id.</param>
public sealed record RoundOutcome(
    Dice Dice,
    RoundBonus? Bonus,
    IReadOnlyList<RaisedGate> Raised,
    IReadOnlyList<int> WinningGates,
    IReadOnlyList<BetResult> Bets,
    IReadOnlyList<PlayerOutcome> Players,
    long TotalStake,
    long TotalReturned)
{
    /// <summary>What the house keeps: negative when the round pays out more than it took.</summary>
    public long HouseNet => TotalStake - TotalReturned;
}

/// <summary>
/// Settles a round against the house. Every bet stands alone — no balancing, no rake (decided by the owner on 2026-10-11:
/// "Phế: 0%"): a winning bet gets back stake × <see cref="Paytable.ReturnMultiple"/> — or stake × the rate Tụ Phú Quý
/// raised that gate to, when it did (<see cref="RaisedGate.Payout"/>, read from what the round STORED at the close and
/// never recomputed) — times the toad's multiplier when the round's bonus fell on its gate; a losing bet gets nothing.
/// Integers only and no division: the house's share is <c>Σ stake − Σ returned</c>, so the round balances to the coin
/// (CLAUDE.md rule 8). Pure and deterministic.
/// </summary>
public static class RoundRules
{
    /// <param name="bets">In placement order (ascending <see cref="PlacedBet.BetId"/>).</param>
    /// <param name="bonus">The round's bonus, if it has one: it must fall on a gate <paramref name="dice"/> win.</param>
    /// <param name="raised">
    /// What Tụ Phú Quý raised at the close, as the round stored it: each gate at most once. A version has one bonus or
    /// the other, never both — the toad lands on a winning gate after the dice, Tụ Phú Quý on any gate before them — so
    /// a round carrying both is refused rather than given an order of application nobody chose.
    /// </param>
    public static RoundOutcome Settle(
        IReadOnlyList<PlacedBet> bets,
        Dice dice,
        RoundBonus? bonus,
        IReadOnlyList<RaisedGate>? raised = null)
    {
        ArgumentNullException.ThrowIfNull(bets);
        var winning = Gates.Winning(dice);
        if (bonus is { } given && !winning.Contains(given.GateId))
        {
            throw new ArgumentException($"The bonus fell on gate {given.GateId}, which these dice do not win.", nameof(bonus));
        }

        var rich = RaisedRates(raised, bonus);

        var results = new List<BetResult>(bets.Count);
        var players = new SortedDictionary<long, (long Stake, long Returned)>();
        long totalStake = 0;
        long totalReturned = 0;
        var previousId = long.MinValue;
        foreach (var bet in bets)
        {
            if (bet.BetId <= previousId)
            {
                throw new ArgumentException("Bets must be in placement order, each id once.", nameof(bets));
            }

            previousId = bet.BetId;
            if (bet.Amount is < 1 or > MoneyLimits.MaxAbsoluteAmount)
            {
                throw new ArgumentException($"Bet {bet.BetId} has an amount out of range: {bet.Amount}.", nameof(bets));
            }

            var returned = Returned(bet, dice, bonus, rich);
            results.Add(new BetResult(bet.BetId, bet.PlayerId, bet.GateId, bet.Amount, returned));
            players.TryGetValue(bet.PlayerId, out var player);
            players[bet.PlayerId] = (checked(player.Stake + bet.Amount), checked(player.Returned + returned));
            totalStake = checked(totalStake + bet.Amount);
            totalReturned = checked(totalReturned + returned);
        }

        // Every sum travels to the ledger and to a JavaScript client: keep them all exactly representable.
        if (totalStake > MoneyLimits.MaxAbsoluteAmount || totalReturned > MoneyLimits.MaxAbsoluteAmount)
        {
            throw new ArgumentException("The round's stakes or returns exceed the JavaScript-safe range.", nameof(bets));
        }

        return new RoundOutcome(
            dice,
            bonus,
            raised is null ? [] : [.. raised],
            winning,
            results,
            [.. players.Select(pair => new PlayerOutcome(pair.Key, pair.Value.Stake, pair.Value.Returned))],
            totalStake,
            totalReturned);
    }

    /// <summary>
    /// The most any version of Sicbo can multiply a win by: the toad's 88 (Tài Phú) against Tụ Phú Quý's 3 (Super). A
    /// ceiling that holds for every version is what <see cref="GateLimits"/> checks, because the limits are a table, not
    /// a version.
    /// </summary>
    public static int HighestBonusMultiple { get; } = Math.Max(BonusMultipliers.Highest, GateBonusSteps.HighestMultiple);

    /// <summary>
    /// The most a bet of <paramref name="amount"/> on <paramref name="gateId"/> can ever get back: its best roll with the
    /// highest bonus the version has. Exact for every JavaScript-safe amount — what a bet's admission checks against the
    /// safe range.
    /// </summary>
    /// <param name="bonusMultiple">
    /// The most this version's bonus multiplies a win by: <see cref="BonusMultipliers.Highest"/> for the toad,
    /// <see cref="GateBonusSteps.HighestMultiple"/> for Tụ Phú Quý, 1 for a version with neither. Left out, the ceiling
    /// of every version (<see cref="HighestBonusMultiple"/>) — the safe answer when the version is not known.
    /// </param>
    public static Int128 MostReturned(int gateId, long amount, int bonusMultiple) =>
        bonusMultiple >= 1
            ? (Int128)amount * Paytable.MostReturned(Gates.Of(gateId)) * bonusMultiple
            : throw new ArgumentOutOfRangeException(nameof(bonusMultiple), bonusMultiple, "A bonus multiplies by at least 1.");

    /// <inheritdoc cref="MostReturned(int, long, int)"/>
    public static Int128 MostReturned(int gateId, long amount) => MostReturned(gateId, amount, HighestBonusMultiple);

    /// <summary>
    /// The raised rate of each gate the round stored, by gate id, checked ascending so a store that reads its rows in
    /// another order is caught here. A raise on "Cược một mặt" is
    /// refused, because that gate's return is a ladder of three (x2 / x3 / x4) and one raised rate cannot say which
    /// rung — which is why <see cref="GateBonusOdds.Super"/> never draws one (its x3 and x4 labels are a list shared by
    /// all six faces, with no gate id: GameWriter3932.js:474-484, CompoBet3932.js:91-97).
    /// </summary>
    private static Dictionary<int, int>? RaisedRates(IReadOnlyList<RaisedGate>? raised, RoundBonus? bonus)
    {
        if (raised is null || raised.Count == 0)
        {
            return null;
        }

        if (bonus is not null)
        {
            throw new ArgumentException("A round carries the toad's bonus or Tụ Phú Quý, never both.", nameof(raised));
        }

        var rates = new Dictionary<int, int>(raised.Count);
        var previousId = 0;
        foreach (var gate in raised)
        {
            if (Gates.Of(gate.GateId).Kind == GateKind.SingleFace)
            {
                throw new ArgumentException($"Gate {gate.GateId} pays a ladder of three, which one raised rate cannot say.", nameof(raised));
            }

            if (gate.GateId <= previousId)
            {
                throw new ArgumentException($"The raised gates must be ascending, each gate once: {gate.GateId} after {previousId}.", nameof(raised));
            }

            previousId = gate.GateId;
            rates.Add(gate.GateId, gate.Payout);
        }

        return rates;
    }

    private static long Returned(PlacedBet bet, Dice dice, RoundBonus? bonus, Dictionary<int, int>? raised)
    {
        var multiple = Paytable.ReturnMultiple(Gates.Of(bet.GateId), dice);
        if (multiple == 0)
        {
            return 0;
        }

        // The rate the round STORED at the close stands in for the gate's own, whatever the paytable says today.
        if (raised is not null && raised.TryGetValue(bet.GateId, out var payout))
        {
            multiple = payout;
        }

        Int128 returned = (Int128)bet.Amount * multiple;
        if (bonus is { } given && given.GateId == bet.GateId)
        {
            returned *= given.Multiplier;
        }

        return returned <= MoneyLimits.MaxAbsoluteAmount
            ? (long)returned
            : throw new ArgumentException($"Bet {bet.BetId} would get back more than the JavaScript-safe range.", nameof(bet));
    }
}
