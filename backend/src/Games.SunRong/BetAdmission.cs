using Platform.Core.Ledger;

namespace Games.SunRong;

/// <summary>One colour and an amount ADDED to it — never a running total (SDBNetworkHandler.ts:219-236).</summary>
public readonly record struct BetStake(Gem Gem, long Amount);

/// <summary>Why a request was refused.</summary>
public enum BetRefusal
{
    /// <summary>No stake, a colour named twice or undefined, an amount out of range — the client never sends one.</summary>
    Malformed = 1,

    /// <summary>The round no longer takes bets, or the request names another round.</summary>
    BettingClosed = 2,

    /// <summary>An amount is below the round's least stake.</summary>
    BelowMinimum = 3,

    /// <summary>A colour's total (what the player would hold with this request in) is over its limit.</summary>
    OverLimit = 4,

    /// <summary>Not enough in the main wallet for the whole request.</summary>
    InsufficientFunds = 5,

    /// <summary>The login that sent it has ended, or is not the bettor's: decided by the store, not by these rules.</summary>
    SessionEnded = 6,
}

/// <summary>
/// The most one player may hold on a colour in one round (owner Q3, 2026-11-05: 100,000,000 on each of the seven colours, as Rồng
/// Hổ and Aviator). Every return a limit allows stays JavaScript-safe: 36 × 100,000,000 is far below 2^53.
/// </summary>
public sealed record GateLimits
{
    private readonly long[] _limits;

    /// <param name="limits">One limit per colour, by code: index 0 is Vàng (1) … index 6 Trắng (7).</param>
    public GateLimits(IReadOnlyList<long> limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        if (limits.Count != Gems.Count)
        {
            throw new ArgumentException("One limit for each of the seven colours, by code (1..7).", nameof(limits));
        }

        for (var index = 0; index < limits.Count; index++)
        {
            var gem = Gems.Of(index + 1);
            if (limits[index] < 1 || RoundRules.MostReturned(gem, limits[index]) > MoneyLimits.MaxAbsoluteAmount)
            {
                throw new ArgumentOutOfRangeException(nameof(limits), limits[index], $"{gem}'s limit is out of range.");
            }
        }

        _limits = [.. limits];
    }

    /// <summary>The owner's per-colour cap (Q3, 2026-11-05): 100,000,000 on each colour.</summary>
    public static GateLimits Default { get; } = new([.. Enumerable.Repeat(BetAdmission.MostStake, Gems.Count)]);

    public long Of(Gem gem) =>
        Enum.IsDefined(gem) ? _limits[(int)gem - 1] : throw new ArgumentOutOfRangeException(nameof(gem), gem, "An undefined gem.");
}

/// <summary>
/// Whether one betting request is taken — a chip on one colour (1952) or the rebet of every colour at once (1953, "Đặt lại" /
/// "X2"). A request is taken WHOLE or refused whole: one request of the player is one money operation
/// (docs/THIET-KE-SUN-RONG.md §6.2). Decided inside the request's ledger transaction, on what it read under its locks: whether
/// the round still takes bets, what the player already holds on each colour of the round, and the player's main balance.
/// Pure: the transaction feeds it and writes what it decides.
/// </summary>
public static class BetAdmission
{
    /// <summary>The owner's least stake (Q3, 2026-11-05): the client's smallest chip (SDBViewController.ts:958).</summary>
    public const long LeastStake = 1_000;

    /// <summary>The owner's most one player may hold on one colour in one round (Q3, 2026-11-05).</summary>
    public const long MostStake = 100_000_000;

    /// <summary>
    /// The request's shape, before anything is read: at least one stake, each colour once and defined, each amount 1 ..
    /// 2^53 − 1. A request that fails here never reaches the database.
    /// </summary>
    public static bool IsWellFormed(IReadOnlyList<BetStake> stakes)
    {
        ArgumentNullException.ThrowIfNull(stakes);
        if (stakes.Count is 0 or > Gems.Count)
        {
            return false;
        }

        var seen = new HashSet<Gem>();
        foreach (var stake in stakes)
        {
            if (!Enum.IsDefined(stake.Gem) || !seen.Add(stake.Gem) || stake.Amount is < 1 or > MoneyLimits.MaxAbsoluteAmount)
            {
                return false;
            }
        }

        return true;
    }

    /// <param name="held">What the player already holds on a colour of this round, read under the transaction's locks.</param>
    /// <param name="balance">The player's main balance, read under the transaction's lock.</param>
    /// <returns>Null when the request is taken whole.</returns>
    public static BetRefusal? Decide(
        IReadOnlyList<BetStake> stakes,
        bool bettingOpen,
        long minimumStake,
        GateLimits limits,
        Func<Gem, long> held,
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

        // The limit is on what the player would HOLD on the colour with this request in.
        if (stakes.Any(stake => held(stake.Gem) + stake.Amount > limits.Of(stake.Gem)))
        {
            return BetRefusal.OverLimit;
        }

        // At most seven amounts of at most 2^53 − 1 each: the sum fits a long.
        var cost = stakes.Sum(stake => stake.Amount);
        return balance < cost ? BetRefusal.InsufficientFunds : null;
    }
}
