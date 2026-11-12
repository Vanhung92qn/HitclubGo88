using Platform.Core.Ledger;

namespace Platform.Core.Live;

/// <summary>One bet line of a round as the settlement reads it: a player's amount on a gate.</summary>
public readonly record struct LiveStake(long PlayerId, short Gate, long Amount);

/// <summary>What the settlement gives one player of a round: their stake, what goes back to their main account, and the rake taken.</summary>
public sealed record LivePlayerResult(long PlayerId, long Stake, long Returned, long Rake);

/// <summary>A round settled: each player's result, and the totals the escrow, the house and the rake account move by.</summary>
public sealed record LiveSettlementResult(IReadOnlyList<LivePlayerResult> Players, long TotalStake, long TotalReturned, long TotalRake)
{
    /// <summary>What the house keeps of the round (negative: what it pays in beyond the stakes). Stake = returned + rake + house.</summary>
    public long HouseNet => TotalStake - TotalReturned - TotalRake;
}

/// <summary>
/// Settles a live round on the Dealer's result, purely (docs/THIET-KE-LIVE.md §5.5): every bet line pays
/// ⌊amount × returnBp / 10 000⌋ — the stake included —, the rake is ⌊(paid − amount) × rakeBp / 10 000⌋ on the WIN part of a winning
/// line, and the player is credited the rest. Integers only, rounded down: what a division leaves stays with the house, in the house
/// account, never lost (CLAUDE.md §3.2 rule 8). The escrow pays exactly the stakes, so stake = returned + rake + house for the round.
/// </summary>
public static class LiveSettlement
{
    /// <summary>The basis points a "1" stands for.</summary>
    public const int BasisPoints = 10_000;

    /// <summary>The largest return a gate may give (×10 000, stake included): a guard against a rule that has gone wrong.</summary>
    public const int MostReturnBp = 100_000_000;

    /// <summary>
    /// The round's result, or null when <paramref name="rules"/> cannot read <paramref name="resultRaw"/> (the round is refunded). A
    /// line on a gate the rules do not name, or a rule out of its range, is a fault of the code: it throws, and the round is paid nothing.
    /// </summary>
    public static LiveSettlementResult? Settle(ILiveRules rules, string resultRaw, IReadOnlyList<LiveStake> stakes)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentException.ThrowIfNullOrWhiteSpace(resultRaw);
        ArgumentNullException.ThrowIfNull(stakes);
        if (rules.RakeBp is < 0 or > BasisPoints)
        {
            throw new ArgumentOutOfRangeException(nameof(rules), rules.RakeBp, "A rake is between 0 and 10 000 basis points.");
        }

        var returns = rules.Returns(resultRaw);
        if (returns is null)
        {
            return null;
        }

        var players = new Dictionary<long, (long Stake, long Returned, long Rake)>();
        foreach (var line in stakes)
        {
            if (line.Amount <= 0 || line.Amount > MoneyLimits.MaxAbsoluteAmount)
            {
                throw new ArgumentOutOfRangeException(nameof(stakes), line.Amount, "A bet line's amount is positive and JavaScript-safe.");
            }

            if (!returns.TryGetValue(line.Gate, out var bp))
            {
                throw new ArgumentException($"Game {rules.GameId}: the result names no return for gate {line.Gate}.", nameof(stakes));
            }

            if (bp is < 0 or > MostReturnBp)
            {
                throw new ArgumentOutOfRangeException(nameof(rules), bp, $"Game {rules.GameId}: gate {line.Gate} returns out of range.");
            }

            // Int128: an amount up to 2^53 times a return up to 10^8 does not fit a long before the division.
            var paid = checked((long)((Int128)line.Amount * bp / BasisPoints));
            var win = paid - line.Amount;
            var rake = win > 0 ? checked((long)((Int128)win * rules.RakeBp / BasisPoints)) : 0;
            var held = players.GetValueOrDefault(line.PlayerId);
            players[line.PlayerId] = (checked(held.Stake + line.Amount), checked(held.Returned + paid - rake), checked(held.Rake + rake));
        }

        var results = players
            .OrderBy(p => p.Key)
            .Select(p => new LivePlayerResult(p.Key, p.Value.Stake, p.Value.Returned, p.Value.Rake))
            .ToList();
        var result = new LiveSettlementResult(
            results,
            results.Aggregate(0L, (sum, p) => checked(sum + p.Stake)),
            results.Aggregate(0L, (sum, p) => checked(sum + p.Returned)),
            results.Aggregate(0L, (sum, p) => checked(sum + p.Rake)));
        if (result.Players.Any(p => p.Returned > MoneyLimits.MaxAbsoluteAmount) || Math.Abs(result.HouseNet) > MoneyLimits.MaxAbsoluteAmount)
        {
            throw new ArgumentOutOfRangeException(nameof(stakes), "A round's payouts are beyond the JavaScript-safe range.");
        }

        return result;
    }
}
