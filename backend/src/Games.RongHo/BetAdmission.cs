using Platform.Core.Ledger;

namespace Games.RongHo;

/// <summary>One gate and an amount on it: a request's total there, or what a request takes there.</summary>
public readonly record struct BetStake(int GateId, long Amount);

/// <summary>
/// One betting request of the client — <c>client-betting-request</c>: its <c>bettingDetails</c>, one per gate, under the
/// request number <c>idx</c> the client gives it (BTGameStateTable3919.js:805-836 <c>_userBetting</c>, fed by
/// <c>_sendCacheBetting</c> at :872-878). Each names the player's TOTAL on that gate in the round —
/// <c>getAllSubmitingGate</c> (bt-betting-gate-manager3919.js:274-283) reads <c>getTotalAmountSubmiting()</c>, the chips
/// the client is showing there less the ones a refusal took back (bt-betting-gate3919.js:151-154) — NEVER an amount to
/// add: a request built while an earlier one is unanswered names that one's gates again, at their totals (its
/// <c>remains</c>). A request is taken or refused WHOLE.
/// </summary>
/// <param name="RequestId">Chosen by the host when it arrives: tells, after a batch whose outcome was unknown, whether it went in.</param>
/// <param name="Index">The client's <c>idx</c>: with the round and the player, the key of a request in the round.</param>
/// <param name="Stakes">The player's total on each gate the request names.</param>
public sealed record BetRequest(Guid RequestId, long LoginId, long PlayerId, long Index, IReadOnlyList<BetStake> Stakes)
{
    /// <summary>
    /// The socket that sent it: a client numbers its requests (idx) on its own, so its <see cref="Remains"/> name ITS
    /// earlier requests. None for a request no client sent (a bot's).
    /// </summary>
    public Guid? Socket { get; init; }

    /// <summary>
    /// The client's <c>remains</c>: its requests still unanswered when it built this one
    /// (BTGameStateTable3919.js:834, <c>Object.keys(_mapPendingMapNumber)</c>), whose chips this one's totals name again.
    /// One of them refused, the client took its chips back: this one is refused too
    /// (<see cref="BetRefusal.NamesARefusedRequest"/>).
    /// </summary>
    public IReadOnlyList<long> Remains { get; init; } = [];

    /// <summary>
    /// The same totals, gate by gate, in any order: a request resent while the first is still on its way (the writer
    /// answers it from the first's answer). Another request under the same number is not.
    /// </summary>
    public bool HasTheStakesOf(IEnumerable<BetStake> stakes)
    {
        ArgumentNullException.ThrowIfNull(stakes);
        return Stakes.OrderBy(stake => stake.GateId).ThenBy(stake => stake.Amount)
            .SequenceEqual(stakes.OrderBy(stake => stake.GateId).ThenBy(stake => stake.Amount));
    }

    /// <summary>
    /// Every total the request names is already the player's on its gate (<paramref name="held"/>): nothing for it to take.
    /// What makes a request under a number already in the round a RESEND of it; one asking for more under that number is
    /// another request (another tab, numbering on its own), refused.
    /// </summary>
    public bool IsMetBy(IReadOnlyDictionary<(long PlayerId, int GateId), long> held)
    {
        ArgumentNullException.ThrowIfNull(held);
        return Stakes.Count > 0 && Stakes.All(stake => held.GetValueOrDefault((PlayerId, stake.GateId)) >= stake.Amount);
    }
}

/// <summary>Why a request was refused.</summary>
public enum BetRefusal
{
    /// <summary>The round no longer takes bets.</summary>
    BettingClosed = 1,

    /// <summary>The login that sent it has ended, or is not the bettor's.</summary>
    SessionEnded = 2,

    /// <summary>A gate's total is below the round's minimum.</summary>
    BelowMinimum = 3,

    /// <summary>A gate's total is over its limit (<see cref="GateLimits"/>).</summary>
    OverLimit = 4,

    /// <summary>Not enough in the main wallet.</summary>
    InsufficientFunds = 5,

    /// <summary>No stake, a gate the version does not have or named twice, an amount out of range — the client never sends one.</summary>
    Malformed = 6,

    /// <summary>
    /// It names a request of its socket this round refused. In its remains: its totals hold that one's chips again, which
    /// the client took back when it heard the refusal (bt-betting-gate3919.js:131, the fail amount) — taking them would
    /// charge for chips the player was shown returned; refused whole, the client takes this one's own chips back too, and
    /// the gates it holds are what the round holds. By its own number: a copy of that one the client resent, whose command
    /// was answered refused (the writer refuses it; a batch never holds two requests of a socket under one number).
    /// </summary>
    NamesARefusedRequest = 7,
}

/// <param name="Taking">
/// What an accepted request takes, gate by gate: its total less what the player already held there, where that is more
/// than nothing. Empty for a refused request — and for an accepted one whose totals were all already met.
/// </param>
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
/// Which requests of a batch are taken, and what each takes — decided inside the batch's ledger transaction, on what it
/// read under its locks: whether the round still takes bets, which logins are live, what each player already has on each
/// gate of the round, and each player's main balance. A request names totals (<see cref="BetRequest"/>): on each of its
/// gates it takes what its total is above what the player holds there, nothing where it is not — the minimum and the
/// gate's limit are the total's, the funds what it takes. Pure: the transaction feeds it and writes what it decides.
/// </summary>
public static class BetAdmission
{
    private static readonly IReadOnlyList<BetStake> Nothing = [];

    /// <param name="requests">In arrival order: a player's earlier request is decided first, and counts for the next.</param>
    /// <param name="liveLogins">Each live login of the batch, with its player.</param>
    /// <param name="held">What each player already has on each gate of this round.</param>
    /// <param name="balances">Each player's main balance, read under the transaction's lock.</param>
    /// <param name="refusedBefore">
    /// Requests of the batch refused before it is decided (a number the round already holds, asked again for more): a
    /// request of their socket naming one of them in its remains is refused.
    /// </param>
    public static IReadOnlyList<BetDecision> Decide(
        IReadOnlyList<BetRequest> requests,
        bool bettingOpen,
        long minimumStake,
        GateLimits limits,
        IReadOnlyDictionary<long, long> liveLogins,
        IReadOnlyDictionary<(long PlayerId, int GateId), long> held,
        IReadOnlyDictionary<long, long> balances,
        IEnumerable<BetRequest> refusedBefore)
    {
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(liveLogins);
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(balances);
        ArgumentNullException.ThrowIfNull(refusedBefore);

        var holding = new Dictionary<(long PlayerId, int GateId), long>(held);
        var left = new Dictionary<long, long>();
        // The requests of a socket the batch refused: a later one of the batch naming one in its remains is refused too.
        var refused = refusedBefore.Where(r => r.Socket is not null).Select(r => (Socket: r.Socket!.Value, r.Index)).ToHashSet();
        var decisions = new List<BetDecision>(requests.Count);
        foreach (var request in requests)
        {
            var decision = Decide(request);
            if (!decision.Accepted && request.Socket is { } socket)
            {
                refused.Add((socket, request.Index));
            }

            decisions.Add(decision);
        }

        return decisions;

        BetDecision Decide(BetRequest request)
        {
            if (Refuse(request) is { } refusal)
            {
                return new BetDecision(request, refusal, Nothing);
            }

            var taking = new List<BetStake>(request.Stakes.Count);
            foreach (var stake in request.Stakes)
            {
                var more = stake.Amount - holding.GetValueOrDefault((request.PlayerId, stake.GateId));
                if (more > 0)
                {
                    taking.Add(new BetStake(stake.GateId, more));
                }
            }

            if (!left.TryGetValue(request.PlayerId, out var balance))
            {
                // A player in the batch whose balance was not read is a bug in the caller; never treat it as zero
                // (CLAUDE.md rule 20) — and never as enough.
                balance = balances.TryGetValue(request.PlayerId, out var read)
                    ? read
                    : throw new ArgumentException($"No balance was read for player {request.PlayerId}.", nameof(balances));
            }

            var cost = taking.Sum(stake => stake.Amount);
            if (balance < cost)
            {
                left[request.PlayerId] = balance;
                return new BetDecision(request, BetRefusal.InsufficientFunds, Nothing);
            }

            left[request.PlayerId] = balance - cost;
            foreach (var stake in taking)
            {
                holding[(request.PlayerId, stake.GateId)] = holding.GetValueOrDefault((request.PlayerId, stake.GateId)) + stake.Amount;
            }

            return new BetDecision(request, null, taking);
        }

        BetRefusal? Refuse(BetRequest request)
        {
            if (request.Stakes.Count == 0
                || request.Stakes.Any(stake => !limits.Board.IsValid(stake.GateId) || stake.Amount is < 1 or > MoneyLimits.MaxAbsoluteAmount)
                || request.Stakes.Select(stake => stake.GateId).Distinct().Count() != request.Stakes.Count)
            {
                return BetRefusal.Malformed;
            }

            if (request.Socket is { } socket && request.Remains.Any(index => refused.Contains((socket, index))))
            {
                return BetRefusal.NamesARefusedRequest;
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

            // The limit is on the TOTAL the request names: what the player would have on the gate with it in.
            if (request.Stakes.Any(stake => stake.Amount > limits.Of(stake.GateId)))
            {
                return BetRefusal.OverLimit;
            }

            return null;
        }
    }
}
