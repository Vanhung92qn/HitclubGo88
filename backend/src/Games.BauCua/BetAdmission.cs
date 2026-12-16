using Platform.Core.Ledger;

namespace Games.BauCua;

/// <summary>One gate and an amount added to it: what a <see cref="BetRequest"/> puts there.</summary>
public readonly record struct BetStake(int GateId, long Amount);

/// <summary>
/// One betting request of the client. Unlike Sicbo (cc30, where a request names the TOTAL on a gate), Bau Cua is Simms:
/// each SELF_BET adds the selected chip to a gate, and a BET_MULTI adds the rebet amounts — the amount is what is ADDED,
/// never a running total (BauCuaController.ts:974-985, 1004-1028). A request is taken or refused whole.
/// </summary>
/// <param name="RequestId">Chosen by the host when it arrives: tells, after a batch whose outcome was unknown, whether it went in.</param>
/// <param name="Index">The request number the host gives it (idx): with the round and the player, the key a resend meets.</param>
/// <param name="Stakes">The amounts this request adds, one per gate it names.</param>
public sealed record BetRequest(Guid RequestId, long LoginId, long PlayerId, long Index, IReadOnlyList<BetStake> Stakes);

/// <summary>Why a request was refused.</summary>
public enum BetRefusal
{
    /// <summary>The round no longer takes bets.</summary>
    BettingClosed = 1,

    /// <summary>The login that sent it has ended, or is not the bettor's.</summary>
    SessionEnded = 2,

    /// <summary>An amount is below the round's minimum.</summary>
    BelowMinimum = 3,

    /// <summary>A gate's total (what the player would hold with this request in) is over its limit (<see cref="GateLimits"/>).</summary>
    OverLimit = 4,

    /// <summary>Not enough in the main wallet.</summary>
    InsufficientFunds = 5,

    /// <summary>No stake, a gate out of 0..5 or named twice, an amount out of range — the client never sends one.</summary>
    Malformed = 6,
}

/// <param name="Taking">What an accepted request adds, gate by gate (all of its stakes). Empty for a refused request.</param>
public readonly record struct BetDecision(BetRequest Request, BetRefusal? Refusal, IReadOnlyList<BetStake> Taking)
{
    public bool Accepted => Refusal is null;

    /// <summary>The money the request takes from the player's main account.</summary>
    public long Taken => Taking.Sum(stake => stake.Amount);
}

/// <summary>
/// The most one player may hold on a gate in one round (owner Q5): the proposed cap is 100,000,000 on each of the six
/// gates. <see cref="Default"/> is that table; every return it allows stays JavaScript-safe.
/// </summary>
public sealed record GateLimits
{
    private readonly long[] _limits;

    public GateLimits(IReadOnlyList<long> limits)
        : this(limits, Paytable.HighestReturn)
    {
    }

    /// <summary>
    /// The limits of a version whose bets can get back up to <paramref name="highestReturn"/> times their stake (a bonus cell's
    /// 1 + profit, docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §8.2): every return they allow stays JavaScript-safe at that multiple.
    /// </summary>
    public GateLimits(IReadOnlyList<long> limits, int highestReturn)
    {
        ArgumentNullException.ThrowIfNull(limits);
        if (limits.Count != Gates.Count)
        {
            throw new ArgumentException("One limit for each of the six gates, by id (0..5).", nameof(limits));
        }

        for (var gateId = 0; gateId < limits.Count; gateId++)
        {
            // Every return a limit allows stays JavaScript-safe (RoundRules.MostReturned is stake x the highest return).
            if (limits[gateId] < 1 || RoundRules.MostReturned(gateId, limits[gateId], highestReturn) > MoneyLimits.MaxAbsoluteAmount)
            {
                throw new ArgumentOutOfRangeException(nameof(limits), limits[gateId], $"Gate {gateId}'s limit is out of range.");
            }
        }

        _limits = [.. limits];
        HighestReturn = highestReturn;
    }

    /// <summary>The most a coin staked can get back under these limits' version: what each limit was checked at.</summary>
    public int HighestReturn { get; }

    /// <summary>The proposed per-gate cap (owner Q5, 2026-10-15): 100,000,000 on each gate.</summary>
    public static GateLimits Default { get; } = new([.. Enumerable.Repeat(100_000_000L, Gates.Count)]);

    public long Of(int gateId) => _limits[Gates.IsValid(gateId) ? gateId : throw new ArgumentOutOfRangeException(nameof(gateId), gateId, "A gate id is 0 to 5.")];
}

/// <summary>
/// Which requests of a batch are taken — decided inside the batch's ledger transaction, on what it read under its locks:
/// whether the round still takes bets, which logins are live, what each player already holds on each gate of the round,
/// and each player's main balance. Each request ADDS its amounts (Bau Cua is Simms): a request is taken whole when the
/// round is open, its login is the bettor's and live, each amount is at least the minimum, no gate would go over its
/// limit, and the player's balance covers it. Pure: the transaction feeds it and writes what it decides. Resends (a
/// request whose (round, player, idx) is already in the round) are filtered out by the store before this runs.
/// </summary>
public static class BetAdmission
{
    private static readonly IReadOnlyList<BetStake> Nothing = [];

    /// <param name="requests">In arrival order: a player's earlier request is decided first, and counts for the next.</param>
    /// <param name="liveLogins">Each live login of the batch, with its player.</param>
    /// <param name="held">What each player already holds on each gate of this round.</param>
    /// <param name="balances">Each player's main balance, read under the transaction's lock.</param>
    public static IReadOnlyList<BetDecision> Decide(
        IReadOnlyList<BetRequest> requests,
        bool bettingOpen,
        long minimumStake,
        GateLimits limits,
        IReadOnlyDictionary<long, long> liveLogins,
        IReadOnlyDictionary<(long PlayerId, int GateId), long> held,
        IReadOnlyDictionary<long, long> balances)
    {
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(liveLogins);
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(balances);

        var holding = new Dictionary<(long PlayerId, int GateId), long>(held);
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
                return new BetDecision(request, refusal, Nothing);
            }

            if (!left.TryGetValue(request.PlayerId, out var balance))
            {
                // A player in the batch whose balance was not read is a bug in the caller; never treat it as zero
                // (CLAUDE.md rule 20) — and never as enough.
                balance = balances.TryGetValue(request.PlayerId, out var read)
                    ? read
                    : throw new ArgumentException($"No balance was read for player {request.PlayerId}.", nameof(balances));
            }

            var cost = request.Stakes.Sum(stake => stake.Amount);
            if (balance < cost)
            {
                left[request.PlayerId] = balance;
                return new BetDecision(request, BetRefusal.InsufficientFunds, Nothing);
            }

            left[request.PlayerId] = balance - cost;
            foreach (var stake in request.Stakes)
            {
                holding[(request.PlayerId, stake.GateId)] = holding.GetValueOrDefault((request.PlayerId, stake.GateId)) + stake.Amount;
            }

            return new BetDecision(request, null, request.Stakes);
        }

        BetRefusal? Refuse(BetRequest request)
        {
            if (request.Stakes.Count == 0
                || request.Stakes.Any(stake => !Gates.IsValid(stake.GateId) || stake.Amount is < 1 or > MoneyLimits.MaxAbsoluteAmount)
                || request.Stakes.Select(stake => stake.GateId).Distinct().Count() != request.Stakes.Count)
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

            if (request.Stakes.Any(stake => stake.Amount < minimumStake))
            {
                return BetRefusal.BelowMinimum;
            }

            // The limit is on what the player would HOLD on the gate with this request in — earlier accepted requests of
            // the batch counted.
            if (request.Stakes.Any(stake =>
                    holding.GetValueOrDefault((request.PlayerId, stake.GateId)) + stake.Amount > limits.Of(stake.GateId)))
            {
                return BetRefusal.OverLimit;
            }

            return null;
        }
    }
}
