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

    /// <summary>The longest Dealer result a round of ours stores (<c>ck_live_bet_round_result</c>, V356).</summary>
    public const int MostResultLength = 512;

    /// <summary>
    /// The round's result, or null when <paramref name="rules"/> cannot read <paramref name="resultRaw"/> (the round is refunded). A
    /// line on a gate the rules do not name, or a rule out of its range, is a fault of the code: it throws, and the round is paid nothing.
    /// </summary>
    /// <param name="rakeBp">The rake to settle with; absent, the rules' own (the reconciliation passes the one a round was settled with).</param>
    public static LiveSettlementResult? Settle(ILiveRules rules, string resultRaw, IReadOnlyList<LiveStake> stakes, int? rakeBp = null) =>
        Price(rules, resultRaw, stakes, rakeBp, faultsThrow: true);

    /// <summary>
    /// The round's result when <paramref name="rules"/> can settle these <paramref name="stakes"/> on <paramref name="resultRaw"/>,
    /// otherwise null — never a throw for what the rules or the stakes are: a result the rules cannot read or that is too long to be
    /// stored, a stored gate the result gives no return or a return out of range, a payout beyond the JavaScript-safe range, rules that
    /// throw on the result. Such a round is frozen and refunded (LiveVoidReason.UnreadableResult), never left closed for ever: it would
    /// hold its game's other rounds (review of C2.6).
    /// </summary>
    /// <param name="rakeBp">The rake to settle with; absent, the rules' own.</param>
    public static LiveSettlementResult? TrySettle(ILiveRules rules, string resultRaw, IReadOnlyList<LiveStake> stakes, int? rakeBp = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentException.ThrowIfNullOrWhiteSpace(resultRaw);
        ArgumentNullException.ThrowIfNull(stakes);
        try
        {
            return Price(rules, resultRaw, stakes, rakeBp, faultsThrow: false);
        }
        catch (Exception)
        {
            // Rules that throw — on the result, on their rake — cannot settle the round: nothing is paid on it, it is refunded.
            return null;
        }
    }

    /// <summary>
    /// What each gate of a settled round brought back, priced by <paramref name="rules"/> on its result: the store keeps the round's total alone
    /// (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.5). Null when the result prices no gate the stakes name, or the gates do not add up to
    /// <paramref name="returned"/> — never told a guess. The one pricing of a gate: the C5 seats' in-game history and the generation-B REST
    /// history both show it (docs/cong/THIET-KE-C5-DOI-B.md §2.9).
    /// </summary>
    public static IReadOnlyDictionary<short, long>? GateReturns(ILiveRules rules, string resultRaw, IReadOnlyDictionary<short, long> stakes, long returned)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(stakes);
        if (rules.Returns(resultRaw) is not { } returns)
        {
            return null;
        }

        var paid = new Dictionary<short, long>(stakes.Count);
        var sum = 0L;
        foreach (var (gate, stake) in stakes)
        {
            if (!returns.TryGetValue(gate, out var bp))
            {
                return null;
            }

            var back = checked(stake * bp / BasisPoints);
            paid[gate] = back;
            sum = checked(sum + back);
        }

        return sum == returned ? paid : null;
    }

    private static LiveSettlementResult? Price(ILiveRules rules, string resultRaw, IReadOnlyList<LiveStake> stakes, int? rakeBp, bool faultsThrow)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentException.ThrowIfNullOrWhiteSpace(resultRaw);
        ArgumentNullException.ThrowIfNull(stakes);
        var rakeOf = rakeBp ?? rules.RakeBp;
        if (rakeOf is < 0 or > BasisPoints)
        {
            return Fault(faultsThrow, new ArgumentOutOfRangeException(nameof(rules), rakeOf, "A rake is between 0 and 10 000 basis points."));
        }

        if (resultRaw.Length > MostResultLength)
        {
            return null;
        }

        var returns = rules.Returns(resultRaw);
        if (returns is null)
        {
            return null;
        }

        // Int128 throughout: an amount up to 2^53 times a return up to 10^8 does not fit a long before the division.
        var players = new Dictionary<long, (Int128 Stake, Int128 Returned, Int128 Rake)>();
        foreach (var line in stakes)
        {
            if (line.Amount <= 0 || line.Amount > MoneyLimits.MaxAbsoluteAmount)
            {
                return Fault(faultsThrow, new ArgumentOutOfRangeException(nameof(stakes), line.Amount, "A bet line's amount is positive and JavaScript-safe."));
            }

            if (!returns.TryGetValue(line.Gate, out var bp))
            {
                return Fault(faultsThrow, new ArgumentException($"Game {rules.GameId}: the result names no return for gate {line.Gate}.", nameof(stakes)));
            }

            if (bp is < 0 or > MostReturnBp)
            {
                return Fault(faultsThrow, new ArgumentOutOfRangeException(nameof(rules), bp, $"Game {rules.GameId}: gate {line.Gate} returns out of range."));
            }

            var paid = (Int128)line.Amount * bp / BasisPoints;
            var win = paid - line.Amount;
            var rake = win > 0 ? win * rakeOf / BasisPoints : 0;
            var held = players.GetValueOrDefault(line.PlayerId);
            players[line.PlayerId] = (held.Stake + line.Amount, held.Returned + paid - rake, held.Rake + rake);
        }

        Int128 totalStake = 0, totalReturned = 0, totalRake = 0;
        foreach (var player in players.Values)
        {
            totalStake += player.Stake;
            totalReturned += player.Returned;
            totalRake += player.Rake;
        }

        Int128 most = MoneyLimits.MaxAbsoluteAmount;
        if (players.Values.Any(p => p.Stake > most || p.Returned > most) || totalStake > most || totalReturned > most || totalRake > most
            || Int128.Abs(totalStake - totalReturned - totalRake) > most)
        {
            return Fault(faultsThrow, new ArgumentOutOfRangeException(nameof(stakes), "A round's payouts are beyond the JavaScript-safe range."));
        }

        var results = players
            .OrderBy(p => p.Key)
            .Select(p => new LivePlayerResult(p.Key, (long)p.Value.Stake, (long)p.Value.Returned, (long)p.Value.Rake))
            .ToList();
        return new LiveSettlementResult(results, (long)totalStake, (long)totalReturned, (long)totalRake);
    }

    private static LiveSettlementResult? Fault(bool faultsThrow, Exception fault) => faultsThrow ? throw fault : null;
}
