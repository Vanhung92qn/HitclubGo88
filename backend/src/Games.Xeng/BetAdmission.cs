using Platform.Core.Ledger;

namespace Games.Xeng;

/// <summary>One gate and an amount on it: a request's total there, or what a request takes there.</summary>
public readonly record struct BetStake(int GateId, long Amount);

/// <summary>
/// One betting request of the client — <c>client-betting-request</c>: its <c>bettingDetails</c>, one per gate. Xeng's client
/// writes NO request number (<c>idx</c>) and no <c>remains</c>: GameState3985.ts:291-314 replaces the cc-common request
/// (BTGameState.ts:1316-1366) with one that sends only the details, the token and the round (docs/HOP-DONG-XENG.md §4.1). So a
/// request is known by its <c>commandId</c>, the client's UUID (game-network.ts:301-305), which its network layer keeps when it
/// resends. Each detail names the player's TOTAL on that gate in the round — confirmed and pending alike — never an amount to
/// add (its <c>getAllSubmitingGate</c>, bt-betting-gate-manager.ts:215-224). A request is taken or refused WHOLE: the client
/// takes back a refused command's chips as one (BTGameState.ts:861-880).
/// </summary>
/// <param name="RequestId">Chosen by the host when it arrives: tells, after a batch whose outcome was unknown, whether it went in.</param>
/// <param name="CommandId">The client's <c>commandId</c>: with the round and the player, the key of a request in the round.</param>
/// <param name="Stakes">The player's total on each gate the request names.</param>
public sealed record BetRequest(Guid RequestId, long LoginId, long PlayerId, string CommandId, IReadOnlyList<BetStake> Stakes)
{
    /// <summary>The longest <c>commandId</c> kept: the client's are 32 hex digits (a UUID without its dashes, game-network.ts:1983-1988).</summary>
    public const int CommandIdMaxLength = 64;

    /// <summary>
    /// A command id the server keeps: 1 to <see cref="CommandIdMaxLength"/> letters, digits, '-' or '_' — every id the client makes,
    /// and never a character a database text cannot hold or that a record of the request uses as a separator. Another is no
    /// request's identity: refused <see cref="BetRefusal.Malformed"/> before anything is read for it.
    /// </summary>
    public static bool IsWellFormedCommandId(string? commandId) =>
        commandId is { Length: > 0 and <= CommandIdMaxLength } && commandId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>
    /// The same totals, gate by gate, in any order: a request resent while the first is still on its way (the writer answers it
    /// from the first's answer). Another request under the same command id is not.
    /// </summary>
    public bool HasTheStakesOf(IEnumerable<BetStake> stakes)
    {
        ArgumentNullException.ThrowIfNull(stakes);
        return Stakes.OrderBy(stake => stake.GateId).ThenBy(stake => stake.Amount)
            .SequenceEqual(stakes.OrderBy(stake => stake.GateId).ThenBy(stake => stake.Amount));
    }

    /// <summary>
    /// Every total the request names is already the player's on its gate (<paramref name="held"/>): nothing for it to take. What
    /// makes a request under a command id already in the round a RESEND of it; one asking for more under that id is refused.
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

    /// <summary>
    /// No stake, a gate that does not exist or named twice, an amount out of range or not a whole number of chips
    /// (<see cref="RoundRules.StakeUnit"/>), no command id or one out of shape (<see cref="BetRequest.IsWellFormedCommandId"/>) — the
    /// client never sends one: its totals are sums of chips, its ids 32 hex digits.
    /// </summary>
    Malformed = 6,
}

/// <param name="Taking">
/// What an accepted request takes, gate by gate: its total less what the player already held there, where that is more than
/// nothing. Empty for a refused request — and for an accepted one whose totals were all already met.
/// </param>
public readonly record struct BetDecision(BetRequest Request, BetRefusal? Refusal, IReadOnlyList<BetStake> Taking)
{
    public bool Accepted => Refusal is null;

    /// <summary>The money the request takes from the player's main account.</summary>
    public long Taken => Taking.Sum(stake => stake.Amount);
}

/// <summary>
/// The most one player may have on a gate in one round: the client's <c>mxa</c>, in coins (GameState3985.ts:374-389). The rules
/// page prints the table (help_info_Xeng_2.png "BẢNG MỨC CƯỢC TỐI ĐA") and the client carries the same numbers
/// (Config3985.ts:209 <c>MAX_BET</c>): 50 M on each fruit gate and BAR, 200 M on Tai and on Xiu. Approved Q4, 2026-11-05. The
/// client refuses a bet over it on its own; the server refuses it too.
/// </summary>
public sealed record GateLimits
{
    private readonly long[] _limits;

    /// <param name="limits">The ten gates' limits, in order of gate id.</param>
    public GateLimits(IReadOnlyList<long> limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        if (limits.Count != Gates.Count)
        {
            throw new ArgumentException("One limit for each of the 10 gates, in order.", nameof(limits));
        }

        for (var i = 0; i < limits.Count; i++)
        {
            // A whole number of chips, and every return it allows stays JavaScript-safe.
            if (limits[i] < RoundRules.StakeUnit || limits[i] % RoundRules.StakeUnit != 0
                || (Int128)limits[i] * Paytable.MostReturnOf(Gates.All[i]) > MoneyLimits.MaxAbsoluteAmount)
            {
                throw new ArgumentOutOfRangeException(nameof(limits), limits[i], $"Gate {i + 1}'s limit is out of range.");
            }
        }

        _limits = [.. limits];
    }

    /// <summary>Tai 200 M · Xiu 200 M · every fruit gate and BAR 50 M.</summary>
    public static GateLimits Approved { get; } = new(
    [
        200_000_000, 200_000_000, 50_000_000, 50_000_000, 50_000_000, 50_000_000, 50_000_000, 50_000_000, 50_000_000, 50_000_000,
    ]);

    public long Of(int gateId) => _limits[(int)Gates.Of(gateId) - 1];
}

/// <summary>
/// Which requests of a batch are taken, and what each takes — decided inside the batch's ledger transaction, on what it read
/// under its locks: whether the round still takes bets, which logins are live, what each player already has on each gate of the
/// round, and each player's main balance. A request names totals (<see cref="BetRequest"/>): on each of its gates it takes what
/// its total is above what the player holds there, nothing where it is not — the minimum and the gate's limit are the total's,
/// the funds what it takes. A player may back Tai and Xiu both, as the client allows. Pure: the transaction feeds it and writes
/// what it decides. Roulette's admission without the request numbers the client does not send (docs/THIET-KE-XENG.md §4.5).
/// </summary>
public static class BetAdmission
{
    private static readonly IReadOnlyList<BetStake> Nothing = [];

    /// <param name="requests">In arrival order: a player's earlier request is decided first, and counts for the next.</param>
    /// <param name="liveLogins">Each live login of the batch, with its player.</param>
    /// <param name="held">What each player already has on each gate of this round.</param>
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
                || !BetRequest.IsWellFormedCommandId(request.CommandId)
                || request.Stakes.Any(stake => !Gates.IsValid(stake.GateId)
                                               || stake.Amount is < 1 or > MoneyLimits.MaxAbsoluteAmount
                                               || stake.Amount % RoundRules.StakeUnit != 0)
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

            if (request.Stakes.Any(stake => stake.Amount > limits.Of(stake.GateId)))
            {
                return BetRefusal.OverLimit;
            }

            return null;
        }
    }
}
