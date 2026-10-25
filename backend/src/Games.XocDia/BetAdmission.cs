using Platform.Core.Ledger;

namespace Games.XocDia;

/// <summary>One gate and an amount to ADD on it (the client sends increments, not totals — see <see cref="PlacedBet"/>).</summary>
public readonly record struct BetIncrement(int GateId, long Amount);

/// <summary>
/// One betting request of the client: a SELF_BET is a single increment (<c>{eid, v}</c>,
/// XocDiaTuLinhNetworkHandler.ts:72-76), a BET_MULTI several (<c>{bs:[{eid, b}]}</c>, :79-85). The amounts are what to ADD
/// on each gate, not totals. A request is taken or refused WHOLE (the client's command is one thing).
/// </summary>
/// <param name="RequestId">Chosen by the host when it arrives.</param>
public sealed record BetRequest(Guid RequestId, long LoginId, long PlayerId, IReadOnlyList<BetIncrement> Increments);

/// <summary>Why a request was refused.</summary>
public enum BetRefusal
{
    /// <summary>The round no longer takes bets.</summary>
    BettingClosed = 1,

    /// <summary>The login that sent it has ended, or is not the bettor's.</summary>
    SessionEnded = 2,

    /// <summary>An increment is below the room's minimum.</summary>
    BelowMinimum = 3,

    /// <summary>A gate's new total would win more than the JavaScript-safe range (the only ceiling — the owner set no limit).</summary>
    OverLimit = 4,

    /// <summary>Not enough in the main wallet for the whole request.</summary>
    InsufficientFunds = 5,

    /// <summary>No increment, a gate out of 0..6 or named twice, an amount out of range — the client never sends one.</summary>
    Malformed = 6,
}

/// <param name="Taken">What an accepted request charges the player's main account; 0 for a refused one.</param>
public readonly record struct BetDecision(BetRequest Request, BetRefusal? Refusal, long Taken)
{
    public bool Accepted => Refusal is null;
}

/// <summary>
/// Which requests of a batch are taken — decided inside the batch's ledger transaction, on what it read under its locks:
/// whether the round still takes bets, which logins are live, what each player already has on each gate, and each player's
/// main balance. Every increment is charged as-is (no "total − held" — this client sends increments). A player's position
/// on a gate may not grow so large its win leaves the JavaScript-safe range (rule 13); the owner set no other limit
/// (2026-10-15). Pure: the transaction feeds it and writes what it decides.
/// </summary>
public static class BetAdmission
{
    /// <param name="requests">In arrival order: a player's earlier request is charged first and counts for the next.</param>
    /// <param name="liveLogins">Each live login of the batch, with its player.</param>
    /// <param name="held">What each player already has on each gate of this round.</param>
    /// <param name="balances">Each player's main balance, read under the transaction's lock.</param>
    public static IReadOnlyList<BetDecision> Decide(
        IReadOnlyList<BetRequest> requests,
        bool bettingOpen,
        long minimumStake,
        IReadOnlyDictionary<long, long> liveLogins,
        IReadOnlyDictionary<(long PlayerId, int GateId), long> held,
        IReadOnlyDictionary<long, long> balances)
    {
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentNullException.ThrowIfNull(liveLogins);
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(balances);

        var position = new Dictionary<(long PlayerId, int GateId), long>(held);
        var left = new Dictionary<long, long>();
        var decisions = new List<BetDecision>(requests.Count);
        foreach (var request in requests)
        {
            decisions.Add(Decide(request));
        }

        return decisions;

        BetDecision Decide(BetRequest request)
        {
            if (Refuse(request) is { } refusal)
            {
                return new BetDecision(request, refusal, 0);
            }

            var cost = request.Increments.Sum(increment => increment.Amount);
            if (!left.TryGetValue(request.PlayerId, out var balance))
            {
                // A player in the batch whose balance was not read is a bug in the caller; never treat it as zero
                // (CLAUDE.md rule 20) — and never as enough.
                balance = balances.TryGetValue(request.PlayerId, out var read)
                    ? read
                    : throw new ArgumentException($"No balance was read for player {request.PlayerId}.", nameof(balances));
            }

            if (balance < cost)
            {
                left[request.PlayerId] = balance;
                return new BetDecision(request, BetRefusal.InsufficientFunds, 0);
            }

            left[request.PlayerId] = balance - cost;
            foreach (var increment in request.Increments)
            {
                var key = (request.PlayerId, increment.GateId);
                position[key] = position.GetValueOrDefault(key) + increment.Amount;
            }

            return new BetDecision(request, null, cost);
        }

        BetRefusal? Refuse(BetRequest request)
        {
            if (request.Increments.Count == 0
                || request.Increments.Any(i => !Gates.IsValid(i.GateId) || i.Amount is < 1 or > MoneyLimits.MaxAbsoluteAmount)
                || request.Increments.Select(i => i.GateId).Distinct().Count() != request.Increments.Count)
            {
                return BetRefusal.Malformed;
            }

            if (!bettingOpen)
            {
                return BetRefusal.BettingClosed;
            }

            // Live, and the bettor's own: a live login of somebody else proves nothing about this player's session.
            if (!liveLogins.TryGetValue(request.LoginId, out var loggedIn) || loggedIn != request.PlayerId)
            {
                return BetRefusal.SessionEnded;
            }

            if (request.Increments.Any(i => i.Amount < minimumStake))
            {
                return BetRefusal.BelowMinimum;
            }

            // No bet limit (owner, 2026-10-15); the only ceiling is that a gate's new total stays JavaScript-safe to pay out.
            foreach (var increment in request.Increments)
            {
                var newTotal = position.GetValueOrDefault((request.PlayerId, increment.GateId)) + increment.Amount;
                if (RoundRules.MostReturned(increment.GateId, newTotal) > MoneyLimits.MaxAbsoluteAmount)
                {
                    return BetRefusal.OverLimit;
                }
            }

            return null;
        }
    }
}
