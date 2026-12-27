using Platform.Core.Ledger;

namespace Games.RongHo;

/// <summary>One gate and an amount added to it: what a <see cref="BetRequest"/> puts there.</summary>
public readonly record struct BetStake(int GateId, long Amount);

/// <summary>
/// One betting request of the client. Each SELF_BET adds the selected chip to a gate, and a BET_MULTI adds the rebet
/// amounts — the amount is what is ADDED, never a running total (RHViewController.ts:959-968, 1623-1642). A request is
/// taken or refused whole.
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

    /// <summary>No stake, a gate the version does not have or named twice, an amount out of range — the client never sends one.</summary>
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
/// The most one player may hold on a gate in one round (owner Q2, 2026-10-28: as Bầu Cua — 100,000,000 on each gate). Every
/// return a limit allows stays JavaScript-safe. How many gates there are, and what each can pay, come from the version's
/// <see cref="IRongHoBoard"/>: seven for the Dual bundle, nineteen for the Ktek one.
/// </summary>
public sealed record GateLimits
{
    private readonly long[] _limits;

    /// <param name="limits">One limit per gate of the Dual bundle, by id: index 0 is gate 1 (Dragon) … index 6 gate 7 (Tiger red).</param>
    public GateLimits(IReadOnlyList<long> limits)
        : this(limits, DualBoard.Instance)
    {
    }

    /// <param name="limits">One limit per gate of <paramref name="board"/>, by id: index 0 is gate 1.</param>
    /// <param name="board">The version these limits belong to.</param>
    public GateLimits(IReadOnlyList<long> limits, IRongHoBoard board)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(board);
        if (limits.Count != board.GateCount)
        {
            throw new ArgumentException($"One limit for each of the {board.GateCount} gates, by id (1..{board.GateCount}).", nameof(limits));
        }

        for (var index = 0; index < limits.Count; index++)
        {
            var gateId = index + 1;
            if (limits[index] < 1 || board.MostReturned(gateId, limits[index]) > MoneyLimits.MaxAbsoluteAmount)
            {
                throw new ArgumentOutOfRangeException(nameof(limits), limits[index], $"Gate {gateId}'s limit is out of range.");
            }
        }

        _limits = [.. limits];
        Board = board;
    }

    /// <summary>The owner's per-gate cap (Q2, 2026-10-28): 100,000,000 on each of the Dual bundle's gates.</summary>
    public static GateLimits Default { get; } = new([.. Enumerable.Repeat(100_000_000L, Gates.Count)]);

    /// <summary>The version these limits belong to — which gate ids exist at all.</summary>
    public IRongHoBoard Board { get; }

    /// <summary>The owner's per-gate cap on every gate of <paramref name="board"/>.</summary>
    public static GateLimits FlatOn(IRongHoBoard board, long limit)
    {
        ArgumentNullException.ThrowIfNull(board);
        return new GateLimits([.. Enumerable.Repeat(limit, board.GateCount)], board);
    }

    public long Of(int gateId) =>
        Board.IsValid(gateId) ? _limits[gateId - 1] : throw new ArgumentOutOfRangeException(nameof(gateId), gateId, $"A gate id is 1 to {Board.GateCount}.");
}

/// <summary>
/// Which requests of a batch are taken — decided inside the batch's ledger transaction, on what it read under its locks:
/// whether the round still takes bets, which logins are live, what each player already holds on each gate of the round,
/// and each player's main balance. Each request ADDS its amounts: a request is taken whole when the round is open, its
/// login is the bettor's and live, each amount is at least the minimum, no gate would go over its limit, and the player's
/// balance covers it. Pure: the transaction feeds it and writes what it decides. Resends (a request whose (round, player,
/// idx) is already in the round) are filtered out by the store before this runs.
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
                || request.Stakes.Any(stake => !limits.Board.IsValid(stake.GateId) || stake.Amount is < 1 or > MoneyLimits.MaxAbsoluteAmount)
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
