using Platform.Core.Ledger;

namespace Games.Qilin;

/// <summary>One gate and an amount ADDED to it — never a running total (900 <c>{eid,v}</c>; 1953 <c>bs:[{eid,v}]</c>).</summary>
public readonly record struct BetStake(Gate Gate, long Amount);

/// <summary>Why a request was refused.</summary>
public enum BetRefusal
{
    /// <summary>No stake, a gate named twice or undefined, an amount out of range.</summary>
    Malformed = 1,

    /// <summary>The round no longer takes bets.</summary>
    BettingClosed = 2,

    /// <summary>An amount is below the round's least stake (the client sends whatever chip is chosen, even 0).</summary>
    BelowMinimum = 3,

    /// <summary>A gate's total (what the player would hold with this request in) is over its limit.</summary>
    OverLimit = 4,

    /// <summary>Not enough in the main wallet for the whole request.</summary>
    InsufficientFunds = 5,

    /// <summary>The login that sent it has ended, or is not the bettor's: decided by the store, not by these rules.</summary>
    SessionEnded = 6,
}

/// <summary>
/// The most one player may hold on a gate in one round (owner Q6, 2026-11-06: 100,000,000 on each gate, as Rồng Hổ and Sun
/// Rồng). Every return a limit allows stays JavaScript-safe: 100,000,000 × 10 × 1.5 is far below 2^53.
/// </summary>
public sealed record GateLimits
{
    private readonly long[] _limits;

    /// <param name="limits">One limit per gate, by id: index 0 is Chẵn … index 6 Lam.</param>
    public GateLimits(IReadOnlyList<long> limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        if (limits.Count != Gates.Count)
        {
            throw new ArgumentException("One limit for each of the seven gates, by id (0..6).", nameof(limits));
        }

        for (var index = 0; index < limits.Count; index++)
        {
            if (limits[index] < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(limits), limits[index], $"{Gates.Of(index)}'s limit is out of range.");
            }
        }

        // A stop wins two gates at once, its parity and its colour: one player at both limits gets both back, on a triple too — what the
        // wire carries stays JavaScript-safe (CLAUDE.md rule 13).
        var mostParity = Gates.All.Where(gate => !Gates.IsColour(gate)).Max(gate => Paytable.MostReturned(gate, limits[(int)gate]));
        var mostColour = Gates.All.Where(Gates.IsColour).Max(gate => Paytable.MostReturned(gate, limits[(int)gate]));
        if (mostParity + mostColour > MoneyLimits.MaxAbsoluteAmount)
        {
            throw new ArgumentOutOfRangeException(nameof(limits), "A parity and a colour at their limits return more than the wire carries.");
        }

        _limits = [.. limits];
    }

    /// <summary>The owner's per-gate cap (Q6, 2026-11-06): 100,000,000 on each gate.</summary>
    public static GateLimits Default { get; } = new([.. Enumerable.Repeat(BetAdmission.MostStake, Gates.Count)]);

    public long Of(Gate gate) =>
        Enum.IsDefined(gate) ? _limits[(int)gate] : throw new ArgumentOutOfRangeException(nameof(gate), gate, "An undefined gate.");
}

/// <summary>
/// Whether one betting request is taken — a chip on one gate (900) or the rebet of every gate at once (1953, "Cược lại phiên
/// trước" / "Cược x2 phiên trước"). A request is taken WHOLE or refused whole: one request of the player is one money operation
/// (docs/THIET-KE-QILIN.md §8.2). Decided inside the request's ledger transaction, on what it read under its locks: whether the
/// round still takes bets, what the player already holds on each gate of the round, and the player's main balance. Pure: the
/// transaction feeds it and writes what it decides.
/// </summary>
public static class BetAdmission
{
    /// <summary>The owner's least stake (Q6, 2026-11-06).</summary>
    public const long LeastStake = 1_000;

    /// <summary>The owner's most one player may hold on one gate in one round (Q6, 2026-11-06).</summary>
    public const long MostStake = 100_000_000;

    /// <summary>
    /// The request's shape, before anything is read: at least one stake, each gate once and defined, each amount 1 ..
    /// 2^53 − 1. A request that fails here never reaches the database.
    /// </summary>
    public static bool IsWellFormed(IReadOnlyList<BetStake> stakes)
    {
        ArgumentNullException.ThrowIfNull(stakes);
        if (stakes.Count is 0 or > Gates.Count)
        {
            return false;
        }

        var seen = new HashSet<Gate>();
        foreach (var stake in stakes)
        {
            if (!Enum.IsDefined(stake.Gate) || !seen.Add(stake.Gate) || stake.Amount is < 1 or > MoneyLimits.MaxAbsoluteAmount)
            {
                return false;
            }
        }

        return true;
    }

    /// <param name="held">What the player already holds on a gate of this round, read under the transaction's locks.</param>
    /// <param name="balance">The player's main balance, read under the transaction's lock.</param>
    /// <returns>Null when the request is taken whole.</returns>
    public static BetRefusal? Decide(
        IReadOnlyList<BetStake> stakes,
        bool bettingOpen,
        long minimumStake,
        GateLimits limits,
        Func<Gate, long> held,
        long balance)
    {
        ArgumentNullException.ThrowIfNull(stakes);
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(held);
        if (!IsWellFormed(stakes))
        {
            return BetRefusal.Malformed;
        }

        if (!bettingOpen)
        {
            return BetRefusal.BettingClosed;
        }

        if (stakes.Any(stake => stake.Amount < minimumStake))
        {
            return BetRefusal.BelowMinimum;
        }

        // The limit is on what the player would HOLD on the gate with this request in.
        if (stakes.Any(stake => held(stake.Gate) + stake.Amount > limits.Of(stake.Gate)))
        {
            return BetRefusal.OverLimit;
        }

        // At most seven amounts of at most 2^53 − 1 each: the sum fits a long.
        var cost = stakes.Sum(stake => stake.Amount);
        return balance < cost ? BetRefusal.InsufficientFunds : null;
    }
}
