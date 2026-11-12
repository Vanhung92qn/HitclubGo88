namespace Platform.Core.Live;

/// <summary>One gate of a bet request and what it puts on it (an increment, never a total).</summary>
public readonly record struct LiveBetLine(short Gate, long Amount);

/// <summary>
/// One bet request of a player — a client frame (Sunwin 1952 one gate, 1953 the rebet's gates; C5 200 its <c>bets</c>), numbered by the
/// host when it arrives (<see cref="RequestId"/>): the request is taken whole or refused whole.
/// </summary>
public sealed record LiveBetRequest(Guid RequestId, long LoginId, long PlayerId, IReadOnlyList<LiveBetLine> Lines)
{
    /// <summary>The request's lines with a gate named twice summed into one, in the order the gates first appear.</summary>
    public IReadOnlyList<LiveBetLine> Merged()
    {
        var merged = new List<LiveBetLine>(Lines.Count);
        foreach (var line in Lines)
        {
            var at = merged.FindIndex(m => m.Gate == line.Gate);
            if (at < 0)
            {
                merged.Add(line);
            }
            else
            {
                merged[at] = new LiveBetLine(line.Gate, checked(merged[at].Amount + line.Amount));
            }
        }

        return merged;
    }

    /// <summary>What the request puts on the round, all its lines.</summary>
    public long Total => Lines.Aggregate(0L, (sum, line) => checked(sum + line.Amount));
}

/// <summary>Why a live bet request was refused (nothing of it taken).</summary>
public enum LiveBetRefusal
{
    /// <summary>The round does not take bets now (closed, frozen, the Dealer's result in, or out of its window).</summary>
    RoundClosed = 1,

    /// <summary>The login that sent it has ended, or is not the player's.</summary>
    SessionEnded,

    /// <summary>No line, or a line of no positive amount.</summary>
    Malformed,

    /// <summary>A gate the game's rules do not name.</summary>
    UnknownGate,

    /// <summary>A line below the least bet.</summary>
    BelowLeast,

    /// <summary>A line that is not a whole number of the stake unit.</summary>
    NotAUnit,

    /// <summary>The player's total on a gate would pass its most.</summary>
    OverGateLimit,

    /// <summary>The player's total on the round would pass its most.</summary>
    OverRoundLimit,

    /// <summary>A gate of a group the player already bets another gate of.</summary>
    ExclusiveGate,

    /// <summary>The player's main balance, read under its lock, does not cover the request.</summary>
    InsufficientFunds,
}

/// <summary>What admission decided for one request: refused for a reason, or taken whole.</summary>
public sealed record LiveBetDecision(LiveBetRequest Request, LiveBetRefusal? Refusal)
{
    public bool Taken => Refusal is null;
}

/// <summary>
/// Decides a batch of live bet requests on what the batch's transaction read under lock (docs/THIET-KE-LIVE.md §5.4): whether the
/// round takes bets, the live logins, what each player already holds on each gate of the round, their main balances. Requests are
/// decided in their order, each whole or not at all, each against the totals and balances the ones before it left. Pure.
/// </summary>
public static class LiveBetAdmission
{
    /// <summary>
    /// The most lines one request names: more than any game has gates, and few enough that a request's sum of JavaScript-safe amounts
    /// can never overflow (128 × 2^53 &lt; 2^63).
    /// </summary>
    public const int MostLines = 128;

    public static IReadOnlyList<LiveBetDecision> Decide(
        ILiveRules rules,
        bool roundOpen,
        IReadOnlyList<LiveBetRequest> requests,
        IReadOnlyDictionary<long, long> livePlayerOfLogin,
        IReadOnlyDictionary<(long PlayerId, short Gate), long> held,
        IReadOnlyDictionary<long, long> balances)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentNullException.ThrowIfNull(livePlayerOfLogin);
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(balances);
        if (!rules.Limits.AreSound)
        {
            throw new ArgumentException($"Game {rules.GameId}: its stake limits cannot be played under.", nameof(rules));
        }

        var gates = rules.Gates.ToHashSet();
        var holding = held.ToDictionary(h => h.Key, h => h.Value);
        var funds = balances.ToDictionary(b => b.Key, b => b.Value);
        var decisions = new List<LiveBetDecision>(requests.Count);
        foreach (var request in requests)
        {
            var refusal = Refuse(rules, roundOpen, request, livePlayerOfLogin, gates, holding, funds);
            if (refusal is null)
            {
                foreach (var line in request.Merged())
                {
                    holding[(request.PlayerId, line.Gate)] = checked(holding.GetValueOrDefault((request.PlayerId, line.Gate)) + line.Amount);
                }

                funds[request.PlayerId] = funds.GetValueOrDefault(request.PlayerId) - request.Total;
            }

            decisions.Add(new LiveBetDecision(request, refusal));
        }

        return decisions;
    }

    private static LiveBetRefusal? Refuse(
        ILiveRules rules,
        bool roundOpen,
        LiveBetRequest request,
        IReadOnlyDictionary<long, long> livePlayerOfLogin,
        HashSet<short> gates,
        Dictionary<(long PlayerId, short Gate), long> holding,
        Dictionary<long, long> funds)
    {
        if (!roundOpen)
        {
            return LiveBetRefusal.RoundClosed;
        }

        if (!livePlayerOfLogin.TryGetValue(request.LoginId, out var player) || player != request.PlayerId)
        {
            return LiveBetRefusal.SessionEnded;
        }

        if (request.Lines.Count is 0 or > MostLines
            || request.Lines.Any(line => line.Amount <= 0 || line.Amount > Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount))
        {
            return LiveBetRefusal.Malformed;
        }

        var lines = request.Merged();
        var limits = rules.Limits;
        if (lines.Any(line => !gates.Contains(line.Gate)))
        {
            return LiveBetRefusal.UnknownGate;
        }

        if (lines.Any(line => line.Amount < limits.LeastBet))
        {
            return LiveBetRefusal.BelowLeast;
        }

        if (lines.Any(line => line.Amount % limits.StakeUnit != 0))
        {
            return LiveBetRefusal.NotAUnit;
        }

        if (lines.Any(line => holding.GetValueOrDefault((request.PlayerId, line.Gate)) + line.Amount > limits.MostPerGate))
        {
            return LiveBetRefusal.OverGateLimit;
        }

        var onTheRound = holding.Where(h => h.Key.PlayerId == request.PlayerId).Sum(h => h.Value);
        if (onTheRound + request.Total > limits.MostPerRound)
        {
            return LiveBetRefusal.OverRoundLimit;
        }

        foreach (var group in rules.ExclusiveGates)
        {
            var touched = group.Where(gate => lines.Any(line => line.Gate == gate) || holding.GetValueOrDefault((request.PlayerId, gate)) > 0)
                .Distinct()
                .Count();
            if (touched > 1)
            {
                return LiveBetRefusal.ExclusiveGate;
            }
        }

        return funds.GetValueOrDefault(request.PlayerId) < request.Total ? LiveBetRefusal.InsufficientFunds : null;
    }
}
