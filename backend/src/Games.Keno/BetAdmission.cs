using Platform.Core.Ledger;

namespace Games.Keno;

/// <summary>One side gate and an amount on it: a request's total there, or what a request takes there.</summary>
public readonly record struct BetStake(int GateId, long Amount);

/// <summary>
/// One betting request of the client — <c>client-betting-request</c> on the side gates: its <c>bettingDetails</c>, one per gate, under the
/// request number <c>idx</c> the client gives it. Keno is cc30 on the cc-common betting path (BTGameStateTable.ts:516-574, docs/HOP-DONG-KENO.md
/// §3.1): each detail names the player's TOTAL on that gate in the round — confirmed and pending alike — NEVER an amount to add. A request is
/// taken or refused WHOLE: the client gives back a refused command's chips as one (GameState3995.ts:241-263).
/// <para>
/// Unlike Sicbo, Baccarat and Roulette, its <c>remains</c> decides nothing: Keno's client never takes an answered request out of them
/// (GameState3995.ts:218-263 replace the framework's handlers, which did), so they name every request of the round, and refusing what names a
/// refused one would refuse every side bet of the round after the first refusal.
/// </para>
/// </summary>
/// <param name="RequestId">Chosen by the host when it arrives: tells, after a batch whose outcome was unknown, whether it went in.</param>
/// <param name="Index">The client's <c>idx</c>: with the round and the player, the key of a request in the round.</param>
/// <param name="Stakes">The player's total on each gate the request names.</param>
public sealed record BetRequest(Guid RequestId, long LoginId, long PlayerId, long Index, IReadOnlyList<BetStake> Stakes)
{
    /// <summary>The same totals, gate by gate, in any order: a request resent while the first is still on its way.</summary>
    public bool HasTheStakesOf(IEnumerable<BetStake> stakes)
    {
        ArgumentNullException.ThrowIfNull(stakes);
        return Stakes.OrderBy(stake => stake.GateId).ThenBy(stake => stake.Amount)
            .SequenceEqual(stakes.OrderBy(stake => stake.GateId).ThenBy(stake => stake.Amount));
    }

    /// <summary>
    /// Every total the request names is already the player's on its gate (<paramref name="held"/>): nothing for it to take — what makes a
    /// request under a number already in the round a RESEND of it; one asking for more under that number is another request, refused.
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
    /// (<see cref="RoundRules.StakeUnit"/>) — the client never sends one: its totals are sums of chips.
    /// </summary>
    Malformed = 6,
}

/// <param name="Taking">
/// What an accepted request takes, gate by gate: its total less what the player already held there, where that is more than nothing.
/// Empty for a refused request — and for an accepted one whose totals were all already met.
/// </param>
public readonly record struct BetDecision(BetRequest Request, BetRefusal? Refusal, IReadOnlyList<BetStake> Taking)
{
    public bool Accepted => Refusal is null;

    /// <summary>The money the request takes from the player's main account.</summary>
    public long Taken => Taking.Sum(stake => stake.Amount);
}

/// <summary>
/// The most one player may have on a side gate in one round, and on the tickets of one set of numbers: the client's <c>mxa</c>, gates 1..20
/// and its 21st key (PopupHelp3995.ts:179-186; betting-gate-manager3995.ts:102-148, which adds up the tickets of the same numbers). The
/// client refuses a bet over it on its own; the server refuses it too. <see cref="Approved"/> is the owner's table (2026-11-05,
/// docs/THIET-KE-KENO.md §4.1): gates the rules popup shows on one row have one limit.
/// </summary>
public sealed record GateLimits
{
    private const long Million = 1_000_000;

    private readonly long[] _gates;

    /// <param name="gates">The twenty gates' limits, in order of gate.</param>
    /// <param name="tickets">The limit on the tickets of one set of numbers.</param>
    public GateLimits(IReadOnlyList<long> gates, long tickets)
    {
        ArgumentNullException.ThrowIfNull(gates);
        if (gates.Count != Gates.All.Count)
        {
            throw new ArgumentException("One limit for each of the 20 gates, in order.", nameof(gates));
        }

        for (var i = 0; i < gates.Count; i++)
        {
            if (gates[i] < RoundRules.StakeUnit || gates[i] % RoundRules.StakeUnit != 0
                || (Int128)gates[i] * Paytable.ReturnHundredths(Gates.All[i]) / 100 > MoneyLimits.MaxAbsoluteAmount)
            {
                throw new ArgumentOutOfRangeException(nameof(gates), gates[i], $"Gate {i + 1}'s limit is out of range.");
            }
        }

        var richest = TicketPaytable.Tiers.Max(tier => tier.ReturnHundredths);
        if (tickets < RoundRules.LeastTicket || tickets % RoundRules.StakeUnit != 0
            || (Int128)tickets * richest / 100 > MoneyLimits.MaxAbsoluteAmount)
        {
            throw new ArgumentOutOfRangeException(nameof(tickets), tickets, "The tickets' limit is out of range.");
        }

        _gates = [.. gates];
        Tickets = tickets;
    }

    /// <summary>
    /// Tài, Xỉu, Chẵn, Lẻ 1,000 M · Lẻ/Chẵn Tài/Xỉu 500 M · Điểm 205 20 M · Rồng, Hổ 900 M · Hòa 200 M · Trên, Dưới 700 M · Giữa 500 M ·
    /// Kim, Thổ 200 M · Mộc, Hỏa 400 M · Thủy 800 M; the tickets of one set of numbers 10 M.
    /// </summary>
    public static GateLimits Approved { get; } = new(
    [
        1_000 * Million, 1_000 * Million, 20 * Million, 900 * Million, 900 * Million,
        200 * Million, 700 * Million, 700 * Million, 500 * Million, 1_000 * Million,
        1_000 * Million, 200 * Million, 400 * Million, 800 * Million, 400 * Million,
        200 * Million, 500 * Million, 500 * Million, 500 * Million, 500 * Million,
    ],
    10 * Million);

    /// <summary>The limit on the tickets of one set of numbers: <c>mxa</c>'s key 21.</summary>
    public long Tickets { get; }

    public long Of(int gateId) => _gates[(int)Gates.Of(gateId) - 1];
}

/// <summary>
/// Which side bet requests of a batch are taken, and what each takes — decided inside the batch's ledger transaction, on what it read under
/// its locks: whether the round still takes bets, which logins are live, what each player already has on each gate of the round, and each
/// player's main balance. A request names totals (<see cref="BetRequest"/>): on each of its gates it takes what its total is above what the
/// player holds there, nothing where it is not — the minimum and the gate's limit are the total's, the funds what it takes. A player may back
/// opposite gates, as the client allows. Pure: the transaction feeds it and writes what it decides. Roulette's admission without the
/// <c>remains</c> rule (docs/THIET-KE-KENO.md §4.5).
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
        return [.. requests.Select(Decide)];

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
                // A player in the batch whose balance was not read is a bug in the caller; never treat it as zero (CLAUDE.md rule 20) —
                // and never as enough.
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
